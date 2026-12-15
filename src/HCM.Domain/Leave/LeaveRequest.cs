using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Leave;

public enum HalfDaySession { None = 0, FirstHalf = 1, SecondHalf = 2 }

public sealed class LeaveRequest : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private LeaveRequest() { }

    public Guid EmployeeId { get; private set; }
    public Guid LeaveTypeId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public HalfDaySession StartSession { get; private set; }
    public HalfDaySession EndSession { get; private set; }
    public decimal Days { get; private set; }
    public string? Reason { get; private set; }
    public string? ContactDuringLeave { get; private set; }
    public Guid? AttachmentFileId { get; private set; }
    public Guid? HandoverEmployeeId { get; private set; }
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }
    public DateTime? SubmittedAt { get; private set; }
    public DateTime? DecidedAt { get; private set; }
    public string? CancellationReason { get; private set; }

    public string SubjectType => WorkflowSubjectTypes.LeaveRequest;
    public DateRange Period => new(StartDate, EndDate);

    public static LeaveRequest Draft(Guid tenantId, Guid employeeId, LeaveType type, DateOnly start, DateOnly end, HalfDaySession startSession,
        HalfDaySession endSession, decimal computedDays, string? reason, Guid? attachmentId, Guid? handoverEmployeeId, string? contact)
    {
        Rule.Ensure(end >= start, "invalid_range", "End date must be on or after start date.");
        Rule.Ensure(type.AllowHalfDay || (startSession == HalfDaySession.None && endSession == HalfDaySession.None),
            "half_day_not_allowed", "Half-day leave is not allowed for this leave type.");
        Rule.Ensure(start != end || startSession != HalfDaySession.SecondHalf || endSession != HalfDaySession.FirstHalf,
            "invalid_sessions", "Invalid half-day combination.");
        Rule.Ensure(computedDays > 0, "zero_days", "The selected period contains no working days.");
        Rule.Ensure(type.MaxConsecutiveDays is null || computedDays <= type.MaxConsecutiveDays, "max_consecutive",
            $"This leave type allows at most {type.MaxConsecutiveDays} consecutive days.");
        Rule.Ensure(type.RequireAttachmentAfterDays is null || computedDays <= type.RequireAttachmentAfterDays || attachmentId is not null,
            "attachment_required", $"An attachment is required for more than {type.RequireAttachmentAfterDays} days.");
        Rule.Ensure(handoverEmployeeId != employeeId, "self_handover", "You cannot hand over to yourself.");

        return new LeaveRequest
        {
            TenantId = tenantId, EmployeeId = employeeId, LeaveTypeId = type.Id, StartDate = start, EndDate = end,
            StartSession = startSession, EndSession = endSession, Days = computedDays, Reason = reason, AttachmentFileId = attachmentId,
            HandoverEmployeeId = handoverEmployeeId, ContactDuringLeave = contact, Status = WorkflowStatus.Draft
        };
    }

    /// <summary>Validates balance and notice and marks the request submitted. The balance check is enforced here as an invariant.</summary>
    public void Submit(LeaveType type, decimal availableBalance, DateOnly today, DateTime now, bool isOnBehalf)
    {
        Rule.Ensure(Status is WorkflowStatus.Draft or WorkflowStatus.Returned, "already_submitted", "This request has already been submitted.");
        Rule.Ensure(isOnBehalf || StartDate.DayNumber - today.DayNumber >= type.MinNoticeDays || StartDate < today,
            "min_notice", $"This leave type requires {type.MinNoticeDays} days notice.");
        if (type.IsBalanceTracked)
        {
            var floor = type.AllowNegativeBalance ? -type.MaxNegativeBalance : 0m;
            Rule.Ensure(availableBalance - Days >= floor, "insufficient_balance",
                $"Insufficient balance: {availableBalance:0.##} available, {Days:0.##} requested.");
        }
        Status = WorkflowStatus.Submitted;
        SubmittedAt = now;
        Raise(new LeaveRequestSubmitted(TenantId, Id, EmployeeId, LeaveTypeId, StartDate, EndDate, Days));
    }

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?>
    {
        ["days"] = Days,
        ["leaveTypeId"] = LeaveTypeId.ToString(),
        ["employeeId"] = EmployeeId.ToString(),
        ["startDate"] = StartDate.ToDateTime(TimeOnly.MinValue),
        ["hasAttachment"] = AttachmentFileId is not null
    };

    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }

    public void OnWorkflowApproved()
    {
        Status = WorkflowStatus.Approved;
        DecidedAt = DateTime.UtcNow;
        Raise(new LeaveRequestApproved(TenantId, Id, EmployeeId, LeaveTypeId, StartDate, EndDate, Days));
    }

    public void OnWorkflowRejected()
    {
        Status = WorkflowStatus.Rejected;
        DecidedAt = DateTime.UtcNow;
        Raise(new LeaveRequestRejected(TenantId, Id, EmployeeId));
    }

    public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;

    public void OnWorkflowCancelled()
    {
        var wasApproved = Status == WorkflowStatus.Approved;
        Status = WorkflowStatus.Cancelled;
        Raise(new LeaveRequestCancelled(TenantId, Id, EmployeeId, LeaveTypeId, Days, wasApproved));
    }

    /// <summary>Cancels an already-approved leave (before it starts or with permission), reversing the ledger.</summary>
    public void CancelApproved(string reason, DateOnly today, bool allowPastCancellation)
    {
        Rule.Ensure(Status == WorkflowStatus.Approved, "not_approved", "Only approved leave can be cancelled this way.");
        Rule.Ensure(allowPastCancellation || StartDate > today, "leave_started", "Leave that has already started cannot be cancelled.");
        CancellationReason = Guard.NotEmpty(reason, nameof(reason), 1000);
        OnWorkflowCancelled();
    }

    public bool OverlapsWith(DateOnly start, DateOnly end) => StartDate <= end && start <= EndDate;
}

public sealed record LeaveRequestSubmitted(Guid TenantId, Guid LeaveRequestId, Guid EmployeeId, Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, decimal Days) : DomainEvent;
public sealed record LeaveRequestApproved(Guid TenantId, Guid LeaveRequestId, Guid EmployeeId, Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, decimal Days) : DomainEvent, IIntegrationEvent;
public sealed record LeaveRequestRejected(Guid TenantId, Guid LeaveRequestId, Guid EmployeeId) : DomainEvent;
public sealed record LeaveRequestCancelled(Guid TenantId, Guid LeaveRequestId, Guid EmployeeId, Guid LeaveTypeId, decimal Days, bool WasApproved) : DomainEvent, IIntegrationEvent;
