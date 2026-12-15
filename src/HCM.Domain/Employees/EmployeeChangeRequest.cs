using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Employees;

public enum EmployeeChangeType { PersonalInfo = 0, BankAccount = 1, Transfer = 2, Promotion = 3, SalaryChange = 4, Separation = 5, ProbationConfirmation = 6, Dependent = 7, Document = 8 }

/// <summary>A proposed change to an employee record that must pass through an approval workflow before being applied.</summary>
public sealed class EmployeeChangeRequest : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private EmployeeChangeRequest() { }

    public Guid EmployeeId { get; private set; }
    public EmployeeChangeType ChangeType { get; private set; }
    public string PayloadJson { get; private set; } = "{}";
    public DateOnly EffectiveDate { get; private set; }
    public string? Comment { get; private set; }
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }
    public DateTime? AppliedAt { get; private set; }

    public string SubjectType => WorkflowSubjectTypes.EmployeeChange;

    public static EmployeeChangeRequest Create(Guid tenantId, Guid employeeId, EmployeeChangeType type, string payloadJson, DateOnly effectiveDate, string? comment) =>
        new() { TenantId = tenantId, EmployeeId = employeeId, ChangeType = type, PayloadJson = payloadJson, EffectiveDate = effectiveDate, Comment = comment, Status = WorkflowStatus.Draft };

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?>
    {
        ["changeType"] = ChangeType.ToString(),
        ["employeeId"] = EmployeeId,
        ["effectiveDate"] = EffectiveDate.ToDateTime(TimeOnly.MinValue)
    };

    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }
    public void OnWorkflowApproved() { Status = WorkflowStatus.Approved; Raise(new EmployeeChangeApproved(TenantId, Id, EmployeeId, ChangeType)); }
    public void OnWorkflowRejected() => Status = WorkflowStatus.Rejected;
    public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;
    public void OnWorkflowCancelled() => Status = WorkflowStatus.Cancelled;

    public void MarkApplied(DateTime at) => AppliedAt = at;
}

public sealed record EmployeeChangeApproved(Guid TenantId, Guid RequestId, Guid EmployeeId, EmployeeChangeType ChangeType) : DomainEvent;
