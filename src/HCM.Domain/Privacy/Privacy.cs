using HCM.Domain.Common;

namespace HCM.Domain.Privacy;

public sealed class ConsentRecord : TenantEntity, IAggregateRoot
{
    private ConsentRecord() { }
    public Guid UserId { get; private set; }
    public string Purpose { get; private set; } = default!;
    public string PolicyVersion { get; private set; } = default!;
    public DateTime GrantedAt { get; private set; }
    public DateTime? WithdrawnAt { get; private set; }
    public string? IpAddress { get; private set; }

    public static ConsentRecord Grant(Guid tenantId, Guid userId, string purpose, string version, DateTime at, string? ip) =>
        new() { TenantId = tenantId, UserId = userId, Purpose = Guard.NotEmpty(purpose, nameof(purpose), 100), PolicyVersion = version, GrantedAt = at, IpAddress = ip };

    public void Withdraw(DateTime at) { Rule.Ensure(WithdrawnAt is null, "already_withdrawn", "Consent already withdrawn."); WithdrawnAt = at; }
    public bool IsActive => WithdrawnAt is null;
}

public enum DataSubjectRequestType { Export = 0, Erasure = 1, Rectification = 2 }
public enum DataSubjectRequestStatus { Pending = 0, InProgress = 1, Completed = 2, Rejected = 3 }

public sealed class DataSubjectRequest : TenantEntity, IAggregateRoot
{
    private DataSubjectRequest() { }
    public Guid EmployeeId { get; private set; }
    public DataSubjectRequestType Type { get; private set; }
    public DataSubjectRequestStatus RequestStatus { get; private set; }
    public string? Notes { get; private set; }
    public Guid? ResultFileId { get; private set; }
    public DateTime RequestedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public DateTime DueAt { get; private set; }

    public static DataSubjectRequest Create(Guid tenantId, Guid employeeId, DataSubjectRequestType type, string? notes, DateTime now) =>
        new() { TenantId = tenantId, EmployeeId = employeeId, Type = type, Notes = notes, RequestedAt = now, DueAt = now.AddDays(30), RequestStatus = DataSubjectRequestStatus.Pending };

    public void Start() => RequestStatus = DataSubjectRequestStatus.InProgress;
    public void Complete(Guid? fileId, DateTime at) { RequestStatus = DataSubjectRequestStatus.Completed; ResultFileId = fileId; CompletedAt = at; }
    public void Reject(string reason, DateTime at) { RequestStatus = DataSubjectRequestStatus.Rejected; Notes = reason; CompletedAt = at; }
}
