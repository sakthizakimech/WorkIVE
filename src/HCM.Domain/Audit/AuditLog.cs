using HCM.Domain.Common;

namespace HCM.Domain.Audit;

public enum AuditAction { Created = 0, Updated = 1, Deleted = 2, Login = 3, Export = 4, View = 5, Approved = 6, Rejected = 7 }

/// <summary>Immutable audit entry with old/new values. Written by the persistence layer; never updated.</summary>
public sealed class AuditLog : Entity, IAggregateRoot, INotAudited
{
    private AuditLog() { }
    public Guid? TenantId { get; private set; }
    public string EntityType { get; private set; } = default!;
    public string EntityId { get; private set; } = default!;
    public AuditAction Action { get; private set; }
    public string? OldValuesJson { get; private set; }
    public string? NewValuesJson { get; private set; }
    public List<string> ChangedColumns { get; private set; } = [];
    public Guid? UserId { get; private set; }
    public string? UserName { get; private set; }
    public string? IpAddress { get; private set; }
    public string? CorrelationId { get; private set; }
    public DateTime At { get; private set; }

    public static AuditLog Create(Guid? tenantId, string entityType, string entityId, AuditAction action, string? oldJson, string? newJson,
        IEnumerable<string> changed, Guid? userId, string? userName, string? ip, string? correlationId, DateTime at) =>
        new()
        {
            TenantId = tenantId, EntityType = entityType, EntityId = entityId, Action = action, OldValuesJson = oldJson, NewValuesJson = newJson,
            ChangedColumns = changed.ToList(), UserId = userId, UserName = userName, IpAddress = ip, CorrelationId = correlationId, At = at
        };
}
