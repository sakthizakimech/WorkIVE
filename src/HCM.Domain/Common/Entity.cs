namespace HCM.Domain.Common;

/// <summary>Base type for all persisted entities: identity, audit columns, soft delete, concurrency and domain events.</summary>
public abstract class Entity : IAuditable, ISoftDeletable
{
    private readonly List<IDomainEvent> _domainEvents = [];

    protected Entity() => Id = Guid.CreateVersion7();

    public Guid Id { get; protected set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? ModifiedAt { get; set; }
    public string? ModifiedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();

    protected static void CheckRule(IBusinessRule rule)
    {
        if (rule.IsBroken()) throw new BusinessRuleValidationException(rule);
    }

    public override bool Equals(object? obj) =>
        obj is Entity other && other.GetType() == GetType() && other.Id == Id;

    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
}

/// <summary>Entity that belongs to exactly one tenant. Filtered globally by TenantId.</summary>
public abstract class TenantEntity : Entity, ITenantScoped
{
    public Guid TenantId { get; set; }
}

/// <summary>Entity that is either a system-wide default (TenantId null) or a tenant override.</summary>
public abstract class TenantOptionalEntity : Entity, ITenantOptional
{
    public Guid? TenantId { get; set; }
}

/// <summary>Marker for aggregate roots: only aggregate roots are loaded and saved through repositories.</summary>
public interface IAggregateRoot;

public interface ITenantScoped
{
    Guid TenantId { get; set; }
}

public interface ITenantOptional
{
    Guid? TenantId { get; set; }
}

public interface IAuditable
{
    DateTime CreatedAt { get; set; }
    string? CreatedBy { get; set; }
    DateTime? ModifiedAt { get; set; }
    string? ModifiedBy { get; set; }
}

public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAt { get; set; }
    string? DeletedBy { get; set; }
}

/// <summary>A record that is valid for a date range. EffectiveTo null means open-ended.</summary>
public interface IEffectiveDated
{
    DateOnly EffectiveFrom { get; }
    DateOnly? EffectiveTo { get; }
}

public static class EffectiveDatedExtensions
{
    public static bool IsEffectiveOn(this IEffectiveDated record, DateOnly date) =>
        record.EffectiveFrom <= date && (record.EffectiveTo is null || record.EffectiveTo >= date);

    public static T? EffectiveOn<T>(this IEnumerable<T> records, DateOnly date) where T : IEffectiveDated =>
        records.Where(r => r.IsEffectiveOn(date)).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();
}

/// <summary>Marker for entities whose changes are excluded from the audit trail (logs, outbox, etc.).</summary>
public interface INotAudited;
