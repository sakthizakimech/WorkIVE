using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Audit;
using HCM.Domain.Common;
using HCM.Domain.Integration;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;

namespace HCM.Infrastructure.Persistence;

/// <summary>
/// Saves the request's changes: stamps audit/tenant columns, converts aggregate deletes to soft deletes, writes audit rows,
/// stores integration events in the outbox and dispatches domain events in-process (handlers run inside the same transaction
/// and may produce further changes/events, which are processed in follow-up rounds).
/// </summary>
public sealed class UnitOfWork(HcmDbContext db, IPublisher publisher, ICurrentUser user, ITenantContext tenant, IClock clock) : IUnitOfWork
{
    private const int MaxDispatchRounds = 10;
    private static readonly HashSet<string> SensitiveProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "AccountNumber", "Iban", "BankAccount", "NationalIdNumber", "TaxIdNumber", "SocialSecurityNumber", "KeyHash", "Secret", "PasswordHash", "P256dh", "Auth"
    };
    private IDbContextTransaction? _tx;

    public bool HasActiveTransaction => _tx is not null;

    public async Task BeginTransactionAsync(CancellationToken ct = default)
    {
        if (_tx is not null) return;
        _tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, ct);
    }

    public async Task CommitTransactionAsync(CancellationToken ct = default)
    {
        if (_tx is null) return;
        try { await _tx.CommitAsync(ct); }
        finally { await _tx.DisposeAsync(); _tx = null; }
    }

    public async Task RollbackTransactionAsync(CancellationToken ct = default)
    {
        if (_tx is null) return;
        try { await _tx.RollbackAsync(ct); }
        finally
        {
            await _tx.DisposeAsync();
            _tx = null;
            db.ChangeTracker.Clear();
        }
    }

    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var total = 0;
        for (var round = 0; round < MaxDispatchRounds; round++)
        {
            var now = clock.UtcNow;
            StampEntities(now);
            var events = CollectEvents();
            WriteOutbox(events, now);
            WriteAudit(now);
            total += await db.SaveChangesAsync(ct);
            if (events.Count == 0) return total;
            foreach (var evt in events)
            {
                var notification = (INotification)Activator.CreateInstance(typeof(DomainEventNotification<>).MakeGenericType(evt.GetType()), evt)!;
                await publisher.Publish(notification, ct);
            }
            if (!db.ChangeTracker.HasChanges() && !db.ChangeTracker.Entries<Entity>().Any(e => e.Entity.DomainEvents.Count > 0)) return total;
        }
        throw new InvalidOperationException("Domain event dispatch did not settle (possible event loop).");
    }

    private void StampEntities(DateTime now)
    {
        var who = user.UserName ?? user.UserId?.ToString() ?? "system";
        foreach (var entry in db.ChangeTracker.Entries<Entity>().ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy = who;
                    if (entry.Entity is ITenantScoped scoped && scoped.TenantId == Guid.Empty)
                        scoped.TenantId = tenant.TenantId ?? throw new InvalidOperationException($"Cannot save {entry.Entity.GetType().Name} without a tenant.");
                    break;
                case EntityState.Modified:
                    entry.Entity.ModifiedAt = now;
                    entry.Entity.ModifiedBy = who;
                    break;
                case EntityState.Deleted when entry.Entity is IAggregateRoot:
                    // Aggregates are soft-deleted; their child rows stay attached to the (now hidden) root.
                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.DeletedAt = now;
                    entry.Entity.DeletedBy = who;
                    foreach (var nav in entry.Navigations.OfType<CollectionEntry>())
                        foreach (var child in db.ChangeTracker.Entries().Where(c => c.State == EntityState.Deleted && nav.CurrentValue?.Cast<object>().Contains(c.Entity) == true).ToList())
                            child.State = EntityState.Unchanged;
                    break;
            }
            // PostgreSQL has no rowversion column: issue a new optimistic-concurrency token for every written row
            // (the original value still guards the UPDATE's WHERE clause).
            if (db.IsPostgreSql && entry.State is EntityState.Added or EntityState.Modified)
                entry.Entity.RowVersion = Guid.NewGuid().ToByteArray();
        }
    }

    private List<IDomainEvent> CollectEvents()
    {
        var withEvents = db.ChangeTracker.Entries<Entity>().Select(e => e.Entity).Where(e => e.DomainEvents.Count > 0).ToList();
        var events = withEvents.SelectMany(e => e.DomainEvents).ToList();
        foreach (var e in withEvents) e.ClearDomainEvents();
        return events;
    }

    private void WriteOutbox(List<IDomainEvent> events, DateTime now)
    {
        foreach (var evt in events.OfType<IIntegrationEvent>())
        {
            var type = evt.GetType();
            var tenantId = type.GetProperty("TenantId", BindingFlags.Public | BindingFlags.Instance)?.GetValue(evt) as Guid? ?? tenant.TenantId;
            db.Set<OutboxMessage>().Add(OutboxMessage.Create(tenantId, $"{type.FullName}, {type.Assembly.GetName().Name}",
                JsonSerializer.Serialize(evt, type, ValueConventions.Json), now));
        }
    }

    private void WriteAudit(DateTime now)
    {
        var correlation = Activity.Current?.TraceId.ToString();
        var entries = db.ChangeTracker.Entries<Entity>()
            .Where(e => e.Entity is not INotAudited && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        foreach (var e in entries)
        {
            var action = e.State switch
            {
                EntityState.Added => AuditAction.Created,
                EntityState.Deleted => AuditAction.Deleted,
                _ when e.Entity.IsDeleted && e.Property(nameof(Entity.IsDeleted)).IsModified => AuditAction.Deleted,
                _ => AuditAction.Updated
            };
            var props = e.Properties.Where(p => !p.Metadata.IsShadowProperty() && p.Metadata.Name is not nameof(Entity.RowVersion)
                and not nameof(Entity.ModifiedAt) and not nameof(Entity.ModifiedBy) and not nameof(Entity.CreatedAt) and not nameof(Entity.CreatedBy)).ToList();
            var changed = e.State == EntityState.Modified ? props.Where(p => p.IsModified).ToList() : props;
            if (e.State == EntityState.Modified && changed.Count == 0) continue;
            object? Safe(PropertyEntry p, object? v) => SensitiveProperties.Contains(p.Metadata.Name) && v is not null ? "***" : v;
            var oldJson = e.State == EntityState.Added ? null : JsonSerializer.Serialize(changed.ToDictionary(p => p.Metadata.Name, p => Safe(p, p.OriginalValue)), ValueConventions.Json);
            var newJson = e.State == EntityState.Deleted ? null : JsonSerializer.Serialize(changed.ToDictionary(p => p.Metadata.Name, p => Safe(p, p.CurrentValue)), ValueConventions.Json);
            var tenantId = e.Entity switch { ITenantScoped s => s.TenantId, ITenantOptional o => o.TenantId, _ => tenant.TenantId };
            db.Set<AuditLog>().Add(AuditLog.Create(tenantId, e.Entity.GetType().Name, e.Entity.Id.ToString(), action, oldJson, newJson,
                e.State == EntityState.Modified ? changed.Select(p => p.Metadata.Name) : [], user.UserId, user.UserName, user.IpAddress, correlation, now));
        }
    }
}
