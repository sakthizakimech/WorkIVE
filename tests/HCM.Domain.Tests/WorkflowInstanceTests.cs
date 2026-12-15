using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Tests;

public class WorkflowInstanceTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly Guid Initiator = Guid.NewGuid();
    private static readonly Guid Manager = Guid.NewGuid();
    private static readonly Guid HrA = Guid.NewGuid();
    private static readonly Guid HrB = Guid.NewGuid();
    private static readonly Guid Finance = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 3, 2, 9, 0, 0, DateTimeKind.Utc);

    private sealed class Subject : IWorkflowSubject
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Guid TenantId => Tenant;
        public string SubjectType => WorkflowSubjectTypes.LeaveRequest;
        public WorkflowStatus Status { get; private set; } = WorkflowStatus.Draft;
        public Guid? InstanceId { get; private set; }
        public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?> { ["days"] = 3m };
        public void OnWorkflowStarted(Guid instanceId) { InstanceId = instanceId; Status = WorkflowStatus.Submitted; }
        public void OnWorkflowApproved() => Status = WorkflowStatus.Approved;
        public void OnWorkflowRejected() => Status = WorkflowStatus.Rejected;
        public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;
        public void OnWorkflowCancelled() => Status = WorkflowStatus.Cancelled;
    }

    private static WorkflowDefinition Definition(bool autoApprove = true)
    {
        var d = WorkflowDefinition.Create(Tenant, "leave", "Leave approval", WorkflowSubjectTypes.LeaveRequest);
        d.Update("Leave approval", 0, null, autoApprove, allowCancel: true, isActive: true);
        return d;
    }

    private static ResolvedLane Lane(string name, ApprovalMode mode, params Guid[] users) =>
        new(name, mode, users.Select(u => new ResolvedApprover(u, null)).ToList(), 24, false);

    /// <summary>Manager, then HR (any one of two) in parallel with Finance.</summary>
    private static List<ResolvedStep> TwoLevels() =>
    [
        new(1, [Lane("Manager", ApprovalMode.AnyOne, Manager)]),
        new(2, [Lane("HR", ApprovalMode.AnyOne, HrA, HrB), Lane("Finance", ApprovalMode.All, Finance)])
    ];

    private static (WorkflowInstance Instance, Subject Subject) Start(List<ResolvedStep>? steps = null, bool autoApprove = true)
    {
        var subject = new Subject();
        var instance = WorkflowInstance.Start(Tenant, Definition(autoApprove), subject, "Leave", null, Initiator, null, "Initiator", steps ?? TwoLevels(), Now);
        return (instance, subject);
    }

    [Fact]
    public void Start_assigns_the_first_level_only()
    {
        var (i, s) = Start();
        Assert.Equal(WorkflowStatus.InProgress, i.Status);
        Assert.Equal(1, i.CurrentSequence);
        Assert.Equal(2, i.TotalSequences);
        Assert.Equal([Manager], i.PendingTasks.Select(t => t.AssigneeUserId));
        Assert.Equal(Now.AddHours(24), i.PendingTasks.Single().DueAt);
        Assert.Equal(WorkflowStatus.Submitted, s.Status);
        Assert.Contains(i.DomainEvents, e => e is WorkflowTasksAssigned);
    }

    [Fact]
    public void Parallel_lanes_must_all_complete_before_approval()
    {
        var (i, s) = Start();
        i.Approve(Manager, "Manager", null, s, Now);
        Assert.Equal(2, i.CurrentSequence);
        Assert.Equal(3, i.PendingTasks.Count());

        i.Approve(HrB, "HR B", null, s, Now);
        // HR lane is AnyOne: HR A's task is closed; Finance still pending.
        Assert.Equal([Finance], i.PendingTasks.Select(t => t.AssigneeUserId));
        Assert.Equal(WorkflowStatus.InProgress, i.Status);

        i.Approve(Finance, "Finance", "ok", s, Now);
        Assert.Equal(WorkflowStatus.Approved, i.Status);
        Assert.Equal(WorkflowStatus.Approved, s.Status);
        Assert.Contains(i.DomainEvents, e => e is WorkflowCompleted { Outcome: WorkflowStatus.Approved });
    }

    [Fact]
    public void Reject_closes_open_tasks_and_requires_a_reason()
    {
        var (i, s) = Start();
        Assert.ThrowsAny<DomainException>(() => i.Reject(Manager, "Manager", "", s, Now));
        i.Reject(Manager, "Manager", "Busy period", s, Now);
        Assert.Equal(WorkflowStatus.Rejected, i.Status);
        Assert.Equal(WorkflowStatus.Rejected, s.Status);
        Assert.Empty(i.PendingTasks);
    }

    [Fact]
    public void Only_assignees_can_act()
    {
        var (i, s) = Start();
        Assert.Throws<ForbiddenException>(() => i.Approve(HrA, "HR A", null, s, Now));
    }

    [Fact]
    public void Returned_request_restarts_from_the_first_level_on_resubmit()
    {
        var (i, s) = Start();
        i.Approve(Manager, "Manager", null, s, Now);
        i.ReturnToInitiator(HrA, "HR A", "Attach the certificate", s, Now);
        Assert.Equal(WorkflowStatus.Returned, i.Status);
        Assert.Empty(i.PendingTasks);

        Assert.ThrowsAny<DomainException>(() => i.Resubmit(Manager, "Manager", null, s, Now));
        i.Resubmit(Initiator, "Initiator", "Attached", s, Now);
        Assert.Equal(1, i.CurrentSequence);
        Assert.Equal([Manager], i.PendingTasks.Select(t => t.AssigneeUserId));
    }

    [Fact]
    public void Delegation_moves_the_task_to_another_user()
    {
        var (i, s) = Start();
        var deputy = Guid.NewGuid();
        Assert.ThrowsAny<DomainException>(() => i.Delegate(Manager, Manager, "Manager", null, Now));
        i.Delegate(Manager, deputy, "Manager", "On leave", Now);
        Assert.Equal([deputy], i.PendingTasks.Select(t => t.AssigneeUserId));
        i.Approve(deputy, "Deputy", null, s, Now);
        Assert.Equal(2, i.CurrentSequence);
    }

    [Fact]
    public void Cancel_is_limited_to_the_initiator_unless_admin()
    {
        var (i, s) = Start();
        Assert.ThrowsAny<DomainException>(() => i.Cancel(Manager, "Manager", null, s, Now, isAdmin: false));
        i.Cancel(Initiator, "Initiator", "Plans changed", s, Now, isAdmin: false);
        Assert.Equal(WorkflowStatus.Cancelled, i.Status);
        Assert.Equal(WorkflowStatus.Cancelled, s.Status);
    }

    [Fact]
    public void No_approvers_auto_approves_when_allowed()
    {
        var (i, s) = Start([new(1, [Lane("Manager", ApprovalMode.AnyOne)])]);
        Assert.Equal(WorkflowStatus.Approved, i.Status);
        Assert.Equal(WorkflowStatus.Approved, s.Status);
    }

    [Fact]
    public void No_approvers_fails_when_auto_approve_is_off() =>
        Assert.ThrowsAny<DomainException>(() => Start([new(1, [Lane("Manager", ApprovalMode.AnyOne)])], autoApprove: false));

    [Fact]
    public void Steps_must_be_numbered_without_gaps()
    {
        var d = Definition();
        WorkflowStepInput Step(int seq) => new(seq, "Step", ApproverType.LineManager, null, ApprovalMode.AnyOne, null, null, SlaBreachAction.Notify, null, null, true, true, false, null);
        Assert.ThrowsAny<DomainException>(() => d.DefineSteps([Step(1), Step(3)], "{}"));
        var version = d.Version;
        d.DefineSteps([Step(1), Step(2), Step(2)], "{}");
        Assert.Equal(version + 1, d.Version);
        Assert.Equal(3, d.Steps.Count);
    }

    [Fact]
    public void Unknown_subject_type_is_rejected() =>
        Assert.ThrowsAny<DomainException>(() => WorkflowDefinition.Create(Tenant, "x", "X", "Payslip"));
}
