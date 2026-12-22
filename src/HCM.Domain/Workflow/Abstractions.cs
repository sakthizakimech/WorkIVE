using HCM.Domain.Common;

namespace HCM.Domain.Workflow;

public enum WorkflowStatus { Draft = 0, Submitted = 1, InProgress = 2, Approved = 3, Rejected = 4, Returned = 5, Cancelled = 6 }

/// <summary>Any aggregate that can be routed through the generic approval engine.</summary>
public interface IWorkflowSubject
{
    Guid Id { get; }
    Guid TenantId { get; }
    string SubjectType { get; }
    WorkflowStatus Status { get; }
    /// <summary>Variables available to step conditions and definition selection (e.g. days, amount, leaveType).</summary>
    IReadOnlyDictionary<string, object?> GetWorkflowContext();
    void OnWorkflowStarted(Guid instanceId);
    void OnWorkflowApproved();
    void OnWorkflowRejected();
    void OnWorkflowReturned();
    void OnWorkflowCancelled();
}

public static class WorkflowSubjectTypes
{
    public const string LeaveRequest = "LeaveRequest";
    public const string AttendanceRegularization = "AttendanceRegularization";
    public const string PayrollRun = "PayrollRun";
    public const string EmployeeChange = "EmployeeChange";
    public const string AssetRequest = "AssetRequest";
    public const string AssetAssignment = "AssetAssignment";
    public const string Onboarding = "Onboarding";
    public const string Offboarding = "Offboarding";
    public const string LetterRequest = "LetterRequest";
    public const string ServiceRequest = "ServiceRequest";
    public const string OvertimeRequest = "OvertimeRequest";
    public const string LeaveEncashment = "LeaveEncashment";
    public const string Loan = "Loan";

    public static readonly string[] All =
    [
        LeaveRequest, AttendanceRegularization, PayrollRun, EmployeeChange, AssetRequest, AssetAssignment, Onboarding,
        Offboarding, LetterRequest, ServiceRequest, OvertimeRequest, LeaveEncashment, Loan
    ];
}

public enum ApproverType { LineManager = 0, NthLevelManager = 1, Role = 2, UserGroup = 3, SpecificUser = 4, DepartmentHead = 5, Initiator = 6, FunctionalManager = 7, PositionManager = 8 }
public enum ApprovalMode { AnyOne = 0, All = 1 }
public enum SlaBreachAction { Notify = 0, Escalate = 1, AutoApprove = 2, AutoReject = 3 }
public enum WorkflowTaskStatus { Pending = 0, Approved = 1, Rejected = 2, Returned = 3, Skipped = 4, Delegated = 5, Escalated = 6, Cancelled = 7 }
public enum WorkflowAction { Submitted = 0, Approved = 1, Rejected = 2, Returned = 3, Cancelled = 4, Delegated = 5, Escalated = 6, Commented = 7, AutoApproved = 8, Resubmitted = 9, Completed = 10, Skipped = 11 }

/// <summary>Resolved approver for a step (a concrete user id).</summary>
public sealed record ResolvedApprover(Guid UserId, string? DisplayName);
