using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Attendance;

public sealed class RegularizationRequest : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private RegularizationRequest() { }

    public Guid EmployeeId { get; private set; }
    public DateOnly WorkDate { get; private set; }
    public DateTime? RequestedInUtc { get; private set; }
    public DateTime? RequestedOutUtc { get; private set; }
    public string Reason { get; private set; } = default!;
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }

    public string SubjectType => WorkflowSubjectTypes.AttendanceRegularization;

    public static RegularizationRequest Create(Guid tenantId, Guid employeeId, DateOnly workDate, DateTime? inUtc, DateTime? outUtc, string reason, DateOnly today, int maxPastDays)
    {
        Rule.Ensure(inUtc is not null || outUtc is not null, "nothing_to_regularize", "Provide a check-in or check-out time.");
        Rule.Ensure(inUtc is null || outUtc is null || outUtc > inUtc, "invalid_times", "Check-out must be after check-in.");
        Rule.Ensure(workDate <= today, "future_date", "Cannot regularize a future date.");
        Rule.Ensure(today.DayNumber - workDate.DayNumber <= maxPastDays, "too_old", $"Regularization is allowed only for the last {maxPastDays} days.");
        return new RegularizationRequest
        {
            TenantId = tenantId, EmployeeId = employeeId, WorkDate = workDate, RequestedInUtc = inUtc, RequestedOutUtc = outUtc,
            Reason = Guard.NotEmpty(reason, nameof(reason), 1000), Status = WorkflowStatus.Submitted
        };
    }

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?>
    {
        ["employeeId"] = EmployeeId.ToString(), ["workDate"] = WorkDate.ToDateTime(TimeOnly.MinValue)
    };

    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }
    public void OnWorkflowApproved() { Status = WorkflowStatus.Approved; Raise(new RegularizationApproved(TenantId, Id, EmployeeId, WorkDate, RequestedInUtc, RequestedOutUtc, Reason)); }
    public void OnWorkflowRejected() => Status = WorkflowStatus.Rejected;
    public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;
    public void OnWorkflowCancelled() => Status = WorkflowStatus.Cancelled;
}

public sealed record RegularizationApproved(Guid TenantId, Guid RequestId, Guid EmployeeId, DateOnly WorkDate, DateTime? InUtc, DateTime? OutUtc, string Reason) : DomainEvent;

/// <summary>Weekly project/task timesheet.</summary>
public sealed class Timesheet : TenantEntity, IAggregateRoot
{
    private readonly List<TimesheetEntry> _entries = [];
    private Timesheet() { }

    public Guid EmployeeId { get; private set; }
    public DateOnly WeekStart { get; private set; }
    public bool IsSubmitted { get; private set; }
    public bool IsApproved { get; private set; }
    public IReadOnlyCollection<TimesheetEntry> Entries => _entries.AsReadOnly();
    public decimal TotalHours => _entries.Sum(e => e.Hours);

    public static Timesheet Create(Guid tenantId, Guid employeeId, DateOnly weekStart) =>
        new() { TenantId = tenantId, EmployeeId = employeeId, WeekStart = weekStart };

    public void SetEntry(DateOnly date, string project, string? task, decimal hours, string? notes)
    {
        Rule.Ensure(!IsSubmitted, "submitted", "Submitted timesheets cannot be edited.");
        Rule.Ensure(date >= WeekStart && date < WeekStart.AddDays(7), "outside_week", "Date is outside this timesheet week.");
        Rule.Ensure(hours is >= 0 and <= 24, "invalid_hours", "Hours must be between 0 and 24.");
        _entries.RemoveAll(e => e.Date == date && e.Project == project && e.Task == task);
        if (hours > 0) _entries.Add(new TimesheetEntry(TenantId, date, project, task, hours, notes));
        Rule.Ensure(_entries.Where(e => e.Date == date).Sum(e => e.Hours) <= 24, "day_overflow", "Total hours for a day cannot exceed 24.");
    }

    public void Submit() { Rule.Ensure(_entries.Count > 0, "empty", "Timesheet has no entries."); IsSubmitted = true; }
    public void Approve() { Rule.Ensure(IsSubmitted, "not_submitted", "Timesheet is not submitted."); IsApproved = true; }
    public void Reopen() { IsSubmitted = false; IsApproved = false; }
}

public sealed class TimesheetEntry : TenantEntity
{
    private TimesheetEntry() { }
    internal TimesheetEntry(Guid tenantId, DateOnly date, string project, string? task, decimal hours, string? notes)
    {
        TenantId = tenantId; Date = date; Project = Guard.NotEmpty(project, nameof(project), 100); Task = task; Hours = hours; Notes = notes;
    }
    public Guid TimesheetId { get; private set; }
    public DateOnly Date { get; private set; }
    public string Project { get; private set; } = default!;
    public string? Task { get; private set; }
    public decimal Hours { get; private set; }
    public string? Notes { get; private set; }
}

/// <summary>Registered biometric terminal that may push punches via API key.</summary>
public sealed class BiometricDevice : TenantEntity, IAggregateRoot
{
    private BiometricDevice() { }
    public string SerialNumber { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Guid? BranchId { get; private set; }
    public string TimeZone { get; private set; } = "UTC";
    public DateTime? LastSyncAt { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static BiometricDevice Register(Guid tenantId, string serial, string name, Guid? branchId, string timeZone) =>
        new() { TenantId = tenantId, SerialNumber = Guard.NotEmpty(serial, nameof(serial), 100), Name = Guard.NotEmpty(name, nameof(name)), BranchId = branchId, TimeZone = timeZone };

    public void MarkSynced(DateTime at) => LastSyncAt = at;
    public void Deactivate() => IsActive = false;
}
