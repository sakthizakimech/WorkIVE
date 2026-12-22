using HCM.Domain.Common;

namespace HCM.Domain.Workflow;

public sealed class WorkflowTask : TenantEntity
{
    private WorkflowTask() { }
    internal WorkflowTask(Guid tenantId, int sequence, int lane, string stepName, Guid assigneeUserId, ApprovalMode mode, DateTime? dueAt, bool requireComment, Guid? delegatedFrom = null)
    {
        TenantId = tenantId;
        Sequence = sequence;
        Lane = lane;
        StepName = stepName;
        AssigneeUserId = assigneeUserId;
        Mode = mode;
        DueAt = dueAt;
        RequireComment = requireComment;
        DelegatedFromUserId = delegatedFrom;
        Status = WorkflowTaskStatus.Pending;
    }
    public Guid WorkflowInstanceId { get; private set; }
    public int Sequence { get; private set; }
    /// <summary>Parallel branch within the sequence; each lane must complete per its own mode.</summary>
    public int Lane { get; private set; }
    public string StepName { get; private set; } = default!;
    public Guid AssigneeUserId { get; private set; }
    public Guid? DelegatedFromUserId { get; private set; }
    public ApprovalMode Mode { get; private set; }
    public WorkflowTaskStatus Status { get; private set; }
    public DateTime? DueAt { get; private set; }
    public DateTime? ActedAt { get; private set; }
    public string? Comment { get; private set; }
    public bool RequireComment { get; private set; }
    public bool SlaBreachNotified { get; private set; }

    public bool IsPending => Status == WorkflowTaskStatus.Pending;

    internal void Complete(WorkflowTaskStatus status, string? comment, DateTime at)
    {
        Status = status;
        Comment = comment;
        ActedAt = at;
    }

    internal void MarkSlaNotified() => SlaBreachNotified = true;
}

public sealed class WorkflowHistoryEntry : TenantEntity
{
    private WorkflowHistoryEntry() { }
    internal WorkflowHistoryEntry(Guid tenantId, WorkflowAction action, Guid? userId, string? userName, string? comment, int? sequence, DateTime at, List<Guid>? attachments)
    {
        TenantId = tenantId;
        Action = action;
        UserId = userId;
        UserName = userName;
        Comment = comment;
        Sequence = sequence;
        At = at;
        AttachmentFileIds = attachments ?? [];
    }
    public Guid WorkflowInstanceId { get; private set; }
    public WorkflowAction Action { get; private set; }
    public Guid? UserId { get; private set; }
    public string? UserName { get; private set; }
    public string? Comment { get; private set; }
    public int? Sequence { get; private set; }
    public DateTime At { get; private set; }
    public List<Guid> AttachmentFileIds { get; private set; } = [];
}

/// <summary>One parallel branch of a sequence with its approvers.</summary>
public sealed record ResolvedLane(string Name, ApprovalMode Mode, IReadOnlyList<ResolvedApprover> Approvers, int? SlaHours, bool RequireComment);

/// <summary>Approvers resolved for one sequence of the definition at runtime. Lanes run in parallel.</summary>
public sealed record ResolvedStep(int Sequence, IReadOnlyList<ResolvedLane> Lanes)
{
    public bool HasApprovers => Lanes.Any(l => l.Approvers.Count > 0);
}

/// <summary>Running approval for a single subject. Holds a snapshot of the resolved steps.</summary>
public sealed class WorkflowInstance : TenantEntity, IAggregateRoot
{
    private readonly List<WorkflowTask> _tasks = [];
    private readonly List<WorkflowHistoryEntry> _history = [];
    private WorkflowInstance() { }

    public Guid WorkflowDefinitionId { get; private set; }
    public int DefinitionVersion { get; private set; }
    public string SubjectType { get; private set; } = default!;
    public Guid SubjectId { get; private set; }
    public string SubjectTitle { get; private set; } = default!;
    public string? SubjectSummary { get; private set; }
    public Guid InitiatorUserId { get; private set; }
    public Guid? InitiatorEmployeeId { get; private set; }
    /// <summary>The employee the request is about (leave applicant, transferred employee…); its approvers may view that employee.</summary>
    public Guid? SubjectEmployeeId { get; private set; }
    /// <summary>Legal entity of company-level requests (payroll runs); group approvers are limited to those covering it.</summary>
    public Guid? SubjectLegalEntityId { get; private set; }
    public void SetSubject(Guid? employeeId, Guid? legalEntityId) { SubjectEmployeeId = employeeId; SubjectLegalEntityId = legalEntityId; }
    public WorkflowStatus Status { get; private set; }
    public int CurrentSequence { get; private set; }
    public int TotalSequences { get; private set; }
    public DateTime SubmittedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    /// <summary>Remaining planned steps (resolved at submit time), serialized as JSON by persistence.</summary>
    public List<ResolvedStep> PlannedSteps { get; private set; } = [];
    public IReadOnlyCollection<WorkflowTask> Tasks => _tasks.AsReadOnly();
    public IReadOnlyCollection<WorkflowHistoryEntry> History => _history.OrderBy(h => h.At).ToList().AsReadOnly();

    public bool IsOpen => Status is WorkflowStatus.Submitted or WorkflowStatus.InProgress;

    public static WorkflowInstance Start(Guid tenantId, WorkflowDefinition definition, IWorkflowSubject subject, string title, string? summary,
        Guid initiatorUserId, Guid? initiatorEmployeeId, string? initiatorName, IReadOnlyList<ResolvedStep> steps, DateTime now)
    {
        var instance = new WorkflowInstance
        {
            TenantId = tenantId,
            WorkflowDefinitionId = definition.Id,
            DefinitionVersion = definition.Version,
            SubjectType = subject.SubjectType,
            SubjectId = subject.Id,
            SubjectTitle = title,
            SubjectSummary = summary,
            InitiatorUserId = initiatorUserId,
            InitiatorEmployeeId = initiatorEmployeeId,
            Status = WorkflowStatus.Submitted,
            SubmittedAt = now,
            PlannedSteps = steps.Where(s => s.HasApprovers)
                .Select(s => s with { Lanes = s.Lanes.Where(l => l.Approvers.Count > 0).ToList() })
                .OrderBy(s => s.Sequence).ToList()
        };
        instance.TotalSequences = instance.PlannedSteps.Count;
        instance._history.Add(new WorkflowHistoryEntry(tenantId, WorkflowAction.Submitted, initiatorUserId, initiatorName, null, null, now, null));
        subject.OnWorkflowStarted(instance.Id);

        if (instance.PlannedSteps.Count == 0)
        {
            Rule.Ensure(definition.AutoApproveWhenNoApprover, "no_approver", "No approver could be resolved for this request.");
            instance._history.Add(new WorkflowHistoryEntry(tenantId, WorkflowAction.AutoApproved, null, "System", "No approver required.", null, now, null));
            instance.Finish(WorkflowStatus.Approved, subject, now);
        }
        else
        {
            instance.ActivateStep(0, now);
        }
        return instance;
    }

    private void ActivateStep(int index, DateTime now)
    {
        var step = PlannedSteps[index];
        CurrentSequence = index + 1;
        Status = WorkflowStatus.InProgress;
        var assignees = new List<Guid>();
        DateTime? firstDue = null;
        for (var lane = 0; lane < step.Lanes.Count; lane++)
        {
            var l = step.Lanes[lane];
            var due = l.SlaHours is > 0 ? now.AddHours(l.SlaHours.Value) : (DateTime?)null;
            if (due is not null && (firstDue is null || due < firstDue)) firstDue = due;
            foreach (var approver in l.Approvers.DistinctBy(a => a.UserId))
            {
                _tasks.Add(new WorkflowTask(TenantId, CurrentSequence, lane, l.Name, approver.UserId, l.Mode, due, l.RequireComment));
                assignees.Add(approver.UserId);
            }
        }
        Raise(new WorkflowTasksAssigned(TenantId, Id, SubjectType, SubjectId, SubjectTitle, assignees.Distinct().ToList(), firstDue));
    }

    public IEnumerable<WorkflowTask> PendingTasks => _tasks.Where(t => t.IsPending);

    public WorkflowTask PendingTaskFor(Guid userId) =>
        _tasks.FirstOrDefault(t => t.IsPending && t.AssigneeUserId == userId)
        ?? throw new ForbiddenException("You have no pending approval task on this request.");

    public void Approve(Guid userId, string? userName, string? comment, IWorkflowSubject subject, DateTime now, List<Guid>? attachments = null)
    {
        EnsureOpen();
        var task = PendingTaskFor(userId);
        Rule.Ensure(!task.RequireComment || !string.IsNullOrWhiteSpace(comment), "comment_required", "A comment is required for this step.");
        task.Complete(WorkflowTaskStatus.Approved, comment, now);
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Approved, userId, userName, comment, task.Sequence, now, attachments));
        AdvanceIfStepComplete(task.Sequence, subject, now);
    }

    public void AutoApprove(Guid taskId, string reason, IWorkflowSubject subject, DateTime now)
    {
        EnsureOpen();
        var task = _tasks.First(t => t.Id == taskId && t.IsPending);
        task.Complete(WorkflowTaskStatus.Approved, reason, now);
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.AutoApproved, null, "System", reason, task.Sequence, now, null));
        AdvanceIfStepComplete(task.Sequence, subject, now);
    }

    private void AdvanceIfStepComplete(int sequence, IWorkflowSubject subject, DateTime now)
    {
        // Only the current round of the sequence counts (a resubmission creates a fresh round).
        var stepTasks = _tasks.Where(t => t.Sequence == sequence && t.Status != WorkflowTaskStatus.Delegated
                                          && t.Status != WorkflowTaskStatus.Escalated && t.Status != WorkflowTaskStatus.Cancelled
                                          && t.Status != WorkflowTaskStatus.Returned && t.Status != WorkflowTaskStatus.Rejected).ToList();
        var lanes = stepTasks.GroupBy(t => t.Lane).ToList();
        var stepDone = lanes.All(lane => lane.First().Mode == ApprovalMode.AnyOne
            ? lane.Any(t => t.Status == WorkflowTaskStatus.Approved)
            : lane.Where(t => t.Status != WorkflowTaskStatus.Skipped).All(t => t.Status == WorkflowTaskStatus.Approved));

        // Close remaining tasks of AnyOne lanes that are already satisfied.
        foreach (var lane in lanes.Where(l => l.First().Mode == ApprovalMode.AnyOne && l.Any(t => t.Status == WorkflowTaskStatus.Approved)))
            foreach (var t in lane.Where(t => t.IsPending)) t.Complete(WorkflowTaskStatus.Skipped, "Completed by another approver.", now);
        if (!stepDone) return;

        if (CurrentSequence >= PlannedSteps.Count)
            Finish(WorkflowStatus.Approved, subject, now);
        else
            ActivateStep(CurrentSequence, now);
    }

    public void Reject(Guid userId, string? userName, string comment, IWorkflowSubject subject, DateTime now)
    {
        EnsureOpen();
        Guard.NotEmpty(comment, "Rejection reason", 2000);
        var task = PendingTaskFor(userId);
        task.Complete(WorkflowTaskStatus.Rejected, comment, now);
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Rejected, userId, userName, comment, task.Sequence, now, null));
        CloseOpenTasks(now);
        Finish(WorkflowStatus.Rejected, subject, now);
    }

    public void ReturnToInitiator(Guid userId, string? userName, string comment, IWorkflowSubject subject, DateTime now)
    {
        EnsureOpen();
        Guard.NotEmpty(comment, "Return reason", 2000);
        var task = PendingTaskFor(userId);
        task.Complete(WorkflowTaskStatus.Returned, comment, now);
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Returned, userId, userName, comment, task.Sequence, now, null));
        CloseOpenTasks(now);
        Status = WorkflowStatus.Returned;
        subject.OnWorkflowReturned();
        Raise(new WorkflowReturned(TenantId, Id, SubjectType, SubjectId, InitiatorUserId, comment));
    }

    /// <summary>Initiator resubmits after a return; restarts from the first step.</summary>
    public void Resubmit(Guid userId, string? userName, string? comment, IWorkflowSubject subject, DateTime now)
    {
        Rule.Ensure(Status == WorkflowStatus.Returned, "not_returned", "Only returned requests can be resubmitted.");
        Rule.Ensure(userId == InitiatorUserId, "not_initiator", "Only the initiator can resubmit.");
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Resubmitted, userId, userName, comment, null, now, null));
        subject.OnWorkflowStarted(Id);
        ActivateStep(0, now);
    }

    public void Cancel(Guid userId, string? userName, string? comment, IWorkflowSubject subject, DateTime now, bool isAdmin)
    {
        Rule.Ensure(IsOpen || Status == WorkflowStatus.Returned, "not_open", "Only open requests can be cancelled.");
        Rule.Ensure(isAdmin || userId == InitiatorUserId, "not_initiator", "Only the initiator can cancel this request.");
        CloseOpenTasks(now);
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Cancelled, userId, userName, comment, null, now, null));
        Finish(WorkflowStatus.Cancelled, subject, now);
    }

    public void Delegate(Guid fromUserId, Guid toUserId, string? fromName, string? comment, DateTime now)
    {
        EnsureOpen();
        Rule.Ensure(fromUserId != toUserId, "self_delegation", "Cannot delegate to yourself.");
        var task = PendingTaskFor(fromUserId);
        Rule.Ensure(!_tasks.Any(t => t.IsPending && t.Sequence == task.Sequence && t.AssigneeUserId == toUserId), "already_assigned", "That user already has this task.");
        task.Complete(WorkflowTaskStatus.Delegated, comment, now);
        _tasks.Add(new WorkflowTask(TenantId, task.Sequence, task.Lane, task.StepName, toUserId, task.Mode, task.DueAt, task.RequireComment, fromUserId));
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Delegated, fromUserId, fromName, comment, task.Sequence, now, null));
        Raise(new WorkflowTasksAssigned(TenantId, Id, SubjectType, SubjectId, SubjectTitle, [toUserId], task.DueAt));
    }

    public void Escalate(Guid taskId, Guid toUserId, DateTime now, int? newSlaHours)
    {
        EnsureOpen();
        var task = _tasks.First(t => t.Id == taskId && t.IsPending);
        task.Complete(WorkflowTaskStatus.Escalated, "Escalated after SLA breach.", now);
        var due = newSlaHours is > 0 ? now.AddHours(newSlaHours.Value) : (DateTime?)null;
        _tasks.Add(new WorkflowTask(TenantId, task.Sequence, task.Lane, task.StepName, toUserId, task.Mode, due, task.RequireComment, task.AssigneeUserId));
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Escalated, null, "System", $"Escalated from SLA breach.", task.Sequence, now, null));
        Raise(new WorkflowTasksAssigned(TenantId, Id, SubjectType, SubjectId, SubjectTitle, [toUserId], due));
    }

    public void MarkSlaNotified(Guid taskId) => _tasks.First(t => t.Id == taskId).MarkSlaNotified();

    public void Comment(Guid userId, string? userName, string comment, DateTime now, List<Guid>? attachments = null) =>
        _history.Add(new WorkflowHistoryEntry(TenantId, WorkflowAction.Commented, userId, userName, Guard.NotEmpty(comment, nameof(comment), 4000), null, now, attachments));

    private void CloseOpenTasks(DateTime now)
    {
        foreach (var t in _tasks.Where(t => t.IsPending)) t.Complete(WorkflowTaskStatus.Cancelled, null, now);
    }

    private void Finish(WorkflowStatus status, IWorkflowSubject subject, DateTime now)
    {
        Status = status;
        CompletedAt = now;
        switch (status)
        {
            case WorkflowStatus.Approved: subject.OnWorkflowApproved(); break;
            case WorkflowStatus.Rejected: subject.OnWorkflowRejected(); break;
            case WorkflowStatus.Cancelled: subject.OnWorkflowCancelled(); break;
        }
        Raise(new WorkflowCompleted(TenantId, Id, SubjectType, SubjectId, status, InitiatorUserId));
    }

    private void EnsureOpen() => Rule.Ensure(IsOpen, "workflow_closed", "This request is no longer awaiting approval.");
}

public sealed record WorkflowTasksAssigned(Guid TenantId, Guid InstanceId, string SubjectType, Guid SubjectId, string Title, IReadOnlyList<Guid> AssigneeUserIds, DateTime? DueAt) : DomainEvent;
public sealed record WorkflowCompleted(Guid TenantId, Guid InstanceId, string SubjectType, Guid SubjectId, WorkflowStatus Outcome, Guid InitiatorUserId) : DomainEvent, IIntegrationEvent;
public sealed record WorkflowReturned(Guid TenantId, Guid InstanceId, string SubjectType, Guid SubjectId, Guid InitiatorUserId, string Comment) : DomainEvent;
