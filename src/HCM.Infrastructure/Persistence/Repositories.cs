using System.Linq.Expressions;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HCM.Infrastructure.Persistence;

/// <summary>Aggregate repository. Loading by id brings the whole aggregate (all owned child collections) so invariants can be enforced.</summary>
public sealed class Repository<T>(HcmDbContext db) : IRepository<T> where T : Entity, IAggregateRoot
{
    private static readonly object Gate = new();
    private static string[]? _aggregatePaths;

    public async Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var tracked = db.ChangeTracker.Entries<T>().FirstOrDefault(e => e.Entity.Id == id)?.Entity;
        if (tracked is not null)
        {
            foreach (var nav in db.Entry(tracked).Collections.Where(c => !c.IsLoaded)) await nav.LoadAsync(ct);
            return tracked;
        }
        IQueryable<T> q = db.Set<T>();
        var paths = AggregatePaths(db.Model);
        foreach (var p in paths) q = q.Include(p);
        if (paths.Length > 1) q = q.AsSplitQuery();
        return await q.FirstOrDefaultAsync(e => e.Id == id, ct);
    }

    public async Task<T> GetRequiredAsync(Guid id, CancellationToken ct = default) =>
        await GetByIdAsync(id, ct) ?? throw new NotFoundException(typeof(T).Name, id);

    public Task<T?> FirstOrDefaultAsync(ISpecification<T> spec, CancellationToken ct = default) => SpecificationEvaluator.Apply(db.Set<T>(), spec).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<T>> ListAsync(ISpecification<T> spec, CancellationToken ct = default) =>
        await SpecificationEvaluator.Apply(db.Set<T>(), spec).ToListAsync(ct);

    public Task<int> CountAsync(ISpecification<T> spec, CancellationToken ct = default) =>
        SpecificationEvaluator.Apply(db.Set<T>(), spec, forCount: true).CountAsync(ct);

    public Task<bool> AnyAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default) => db.Set<T>().AnyAsync(predicate, ct);

    public async Task AddAsync(T entity, CancellationToken ct = default) => await db.Set<T>().AddAsync(entity, ct);
    public Task AddRangeAsync(IEnumerable<T> entities, CancellationToken ct = default) => db.Set<T>().AddRangeAsync(entities, ct);
    public void Update(T entity) { if (db.Entry(entity).State == EntityState.Detached) db.Set<T>().Update(entity); }
    public void Remove(T entity) => db.Set<T>().Remove(entity);

    /// <summary>Include paths for every collection navigation reachable from the root (child entities of the aggregate).</summary>
    private static string[] AggregatePaths(IModel model)
    {
        if (_aggregatePaths is not null) return _aggregatePaths;
        lock (Gate)
        {
            var paths = new List<string>();
            void Walk(IEntityType type, string prefix, int depth)
            {
                if (depth > 3) return;
                foreach (var nav in type.GetNavigations().Where(n => n.IsCollection && !n.IsOnDependent))
                {
                    var path = prefix.Length == 0 ? nav.Name : $"{prefix}.{nav.Name}";
                    paths.Add(path);
                    Walk(nav.TargetEntityType, path, depth + 1);
                }
            }
            Walk(model.FindEntityType(typeof(T))!, "", 0);
            // Only leaf paths are needed: "A.B" already includes "A".
            _aggregatePaths = paths.Where(p => !paths.Any(o => o.StartsWith(p + ".", StringComparison.Ordinal))).ToArray();
            return _aggregatePaths;
        }
    }
}

internal static class SpecificationEvaluator
{
    public static IQueryable<T> Apply<T>(IQueryable<T> query, ISpecification<T> spec, bool forCount = false) where T : class
    {
        if (spec.Criteria is not null) query = query.Where(spec.Criteria);
        if (forCount) return query;
        query = spec.Includes.Aggregate(query, (q, i) => q.Include(i));
        query = spec.IncludeStrings.Aggregate(query, (q, i) => q.Include(i));
        if (spec.OrderBy is not null) query = query.OrderBy(spec.OrderBy);
        else if (spec.OrderByDescending is not null) query = query.OrderByDescending(spec.OrderByDescending);
        if (spec.Skip is { } skip) query = query.Skip(skip);
        if (spec.Take is { } take) query = query.Take(take);
        if (spec.AsNoTracking) query = query.AsNoTracking();
        if (spec.AsSplitQuery || spec.Includes.Count + spec.IncludeStrings.Count > 1) query = query.AsSplitQuery();
        return query;
    }
}

/// <summary>Query access for read handlers. Shares the request's DbContext; no-tracking unless AsTracking() is requested.</summary>
public sealed class ReadStore(HcmDbContext db) : IReadStore
{
    public IQueryable<T> Query<T>() where T : class => db.Set<T>().AsNoTracking();

    public IQueryable<T> QueryIncludingDeleted<T>() where T : class
    {
        // Re-apply the tenant restriction that IgnoreQueryFilters removes.
        var q = db.Set<T>().IgnoreQueryFilters().AsNoTracking();
        var tenantId = db.CurrentTenantId;
        if (typeof(ITenantScoped).IsAssignableFrom(typeof(T)))
            return q.Where(e => EF.Property<Guid>(e, nameof(ITenantScoped.TenantId)) == tenantId);
        if (typeof(ITenantOptional).IsAssignableFrom(typeof(T)))
            return q.Where(e => EF.Property<Guid?>(e, nameof(ITenantOptional.TenantId)) == null || EF.Property<Guid?>(e, nameof(ITenantOptional.TenantId)) == tenantId);
        return q;
    }

    public IQueryable<T> QueryAllTenants<T>() where T : class
    {
        var q = db.Set<T>().IgnoreQueryFilters().AsNoTracking();
        return typeof(ISoftDeletable).IsAssignableFrom(typeof(T)) ? q.Where(e => !EF.Property<bool>(e, nameof(ISoftDeletable.IsDeleted))) : q;
    }
}
