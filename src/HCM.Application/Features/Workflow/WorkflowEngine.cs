using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Workflow;

/// <summary>Generic approval engine used by every module (leave, attendance, payroll, employee changes, assets, letters, custom requests).</summary>
public interface IWorkflowEngine
{
    /// <summary>Selects the matching definition, resolves approvers and starts the instance. <paramref name="subjectEmployeeId"/> drives manager resolution.</summary>
    Task<WorkflowInstance> SubmitAsync(IWorkflowSubject subject, string title, string? summary, Guid? subjectEmployeeId, CancellationToken ct, Guid? subjectLegalEntityId = null);
    Task ApproveAsync(Guid instanceId, string? comment, List<Guid>? attachments, CancellationToken ct);
    Task RejectAsync(Guid instanceId, string comment, CancellationToken ct);
    Task ReturnAsync(Guid instanceId, string comment, CancellationToken ct);
    Task ResubmitAsync(Guid instanceId, string? comment, CancellationToken ct);
    Task CancelAsync(Guid instanceId, string? comment, CancellationToken ct);
    Task DelegateAsync(Guid instanceId, Guid toUserId, string? comment, CancellationToken ct);
    Task CommentAsync(Guid instanceId, string comment, List<Guid>? attachments, CancellationToken ct);
    Task<WorkflowInstance?> FindBySubjectAsync(string subjectType, Guid subjectId, CancellationToken ct);
    /// <summary>Applies SLA breach actions (notify / escalate / auto-approve / auto-reject). Called by a recurring job per tenant.</summary>
    Task<int> ProcessSlaAsync(CancellationToken ct);
}

public sealed class WorkflowEngine(
    IRepository<WorkflowDefinition> definitions,
    IRepository<WorkflowInstance> instances,
    IReadStore db,
    IWorkflowSubjectStore subjects,
    IApproverResolver resolver,
    IExpressionEvaluator evaluator,
    ICurrentUser user,
    ITenantContext tenant,
    IClock clock,
    IAccessService access,
    INotificationService notifications,
    ILogger<WorkflowEngine> logger) : IWorkflowEngine
{
    public async Task<WorkflowInstance> SubmitAsync(IWorkflowSubject subject, string title, string? summary, Guid? subjectEmployeeId, CancellationToken ct, Guid? subjectLegalEntityId = null)
    {
        var tenantId = tenant.RequireTenantId();
        var initiator = user.RequireUserId();
        var context = subject.GetWorkflowContext();

        var candidates = await definitions.ListAsync(new ActiveDefinitionsSpec(subject.SubjectType), ct);
        var definition = candidates.OrderByDescending(d => d.Priority)
            .FirstOrDefault(d => string.IsNullOrWhiteSpace(d.TriggerCondition) || SafeBool(d.TriggerCondition!, context))
            ?? throw new DomainException($"No active approval workflow is configured for {subject.SubjectType}.", "workflow_missing");

        var steps = new List<ResolvedStep>();
        var delegations = await db.Query<ApprovalDelegation>()
            .Where(d => d.IsActive && d.StartsAt <= clock.UtcNow && d.EndsAt >= clock.UtcNow).ToListAsync(ct);

        foreach (var group in definition.Steps.GroupBy(s => s.Sequence).OrderBy(g => g.Key))
        {
            var lanes = new List<ResolvedLane>();
            foreach (var step in group)
            {
                if (!string.IsNullOrWhiteSpace(step.Condition) && !SafeBool(step.Condition!, context)) continue;
                var approvers = (await resolver.ResolveAsync(step.ApproverType, step.ApproverValue, subjectEmployeeId, initiator, ct, subjectLegalEntityId)).ToList();
                if (step.SkipIfApproverIsInitiator) approvers.RemoveAll(a => a.UserId == initiator);
                // Apply out-of-office delegation.
                approvers = approvers.Select(a =>
                {
                    var d = delegations.FirstOrDefault(x => x.FromUserId == a.UserId && x.AppliesTo(subject.SubjectType, clock.UtcNow));
                    return d is null ? a : new ResolvedApprover(d.ToUserId, a.DisplayName + " (delegated)");
                }).DistinctBy(a => a.UserId).ToList();
                lanes.Add(new ResolvedLane(step.Name, step.Mode, approvers, step.SlaHours, step.RequireComment));
            }
            if (lanes.Count > 0) steps.Add(new ResolvedStep(group.Key, lanes));
        }

        var instance = WorkflowInstance.Start(tenantId, definition, subject, title, summary, initiator, user.EmployeeId, user.UserName, steps, clock.UtcNow);
        instance.SetSubject(subjectEmployeeId, subjectLegalEntityId);
        await instances.AddAsync(instance, ct);
        logger.LogInformation("Workflow {Definition} v{Version} started for {SubjectType} {SubjectId} with {Steps} step(s)",
            definition.Code, definition.Version, subject.SubjectType, subject.Id, instance.TotalSequences);
        return instance;
    }

    public async Task ApproveAsync(Guid instanceId, string? comment, List<Guid>? attachments, CancellationToken ct)
    {
        var (instance, subject) = await LoadAsync(instanceId, ct);
        instance.Approve(user.RequireUserId(), user.UserName, comment, subject, clock.UtcNow, attachments);
    }

    public async Task RejectAsync(Guid instanceId, string comment, CancellationToken ct)
    {
        var (instance, subject) = await LoadAsync(instanceId, ct);
        instance.Reject(user.RequireUserId(), user.UserName, comment, subject, clock.UtcNow);
    }

    public async Task ReturnAsync(Guid instanceId, string comment, CancellationToken ct)
    {
        var (instance, subject) = await LoadAsync(instanceId, ct);
        instance.ReturnToInitiator(user.RequireUserId(), user.UserName, comment, subject, clock.UtcNow);
    }

    public async Task ResubmitAsync(Guid instanceId, string? comment, CancellationToken ct)
    {
        var (instance, subject) = await LoadAsync(instanceId, ct);
        instance.Resubmit(user.RequireUserId(), user.UserName, comment, subject, clock.UtcNow);
    }

    public async Task CancelAsync(Guid instanceId, string? comment, CancellationToken ct)
    {
        var (instance, subject) = await LoadAsync(instanceId, ct);
        var isAdmin = await access.HasPermissionAsync(Domain.Security.Permissions.Workflow.Admin, ct);
        instance.Cancel(user.RequireUserId(), user.UserName, comment, subject, clock.UtcNow, isAdmin);
    }

    public async Task DelegateAsync(Guid instanceId, Guid toUserId, string? comment, CancellationToken ct)
    {
        var (instance, _) = await LoadAsync(instanceId, ct);
        instance.Delegate(user.RequireUserId(), toUserId, user.UserName, comment, clock.UtcNow);
    }

    public async Task CommentAsync(Guid instanceId, string comment, List<Guid>? attachments, CancellationToken ct)
    {
        var instance = await instances.FirstOrDefaultAsync(new InstanceWithDetailsSpec(instanceId), ct) ?? throw new NotFoundException("Workflow", instanceId);
        var me = user.RequireUserId();
        var involved = instance.InitiatorUserId == me || instance.Tasks.Any(t => t.AssigneeUserId == me)
                       || await access.HasPermissionAsync(Domain.Security.Permissions.Workflow.ViewAll, ct);
        if (!involved) throw new ForbiddenException("You are not a participant in this request.");
        instance.Comment(me, user.UserName, comment, clock.UtcNow, attachments);
        var recipients = instance.Tasks.Select(t => t.AssigneeUserId).Append(instance.InitiatorUserId).Where(u => u != me).Distinct().ToList();
        await notifications.NotifyAsync(new NotificationRequest(instance.TenantId, recipients, "workflow.comment",
            new Dictionary<string, string> { ["title"] = instance.SubjectTitle, ["comment"] = comment, ["by"] = user.UserName ?? "" },
            $"/approvals/{instance.Id}"), ct);
    }

    public Task<WorkflowInstance?> FindBySubjectAsync(string subjectType, Guid subjectId, CancellationToken ct) =>
        instances.FirstOrDefaultAsync(new InstanceBySubjectSpec(subjectType, subjectId), ct);

    public async Task<int> ProcessSlaAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var open = await instances.ListAsync(new BreachedInstancesSpec(now), ct);
        var processed = 0;
        foreach (var instance in open)
        {
            var definition = await definitions.FirstOrDefaultAsync(new DefinitionWithStepsSpec(instance.WorkflowDefinitionId), ct);
            foreach (var task in instance.Tasks.Where(t => t.IsPending && t.DueAt < now && !t.SlaBreachNotified).ToList())
            {
                var stepDef = definition?.Steps.Where(s => s.Sequence == task.Sequence).ElementAtOrDefault(task.Lane);
                var action = stepDef?.SlaAction ?? SlaBreachAction.Notify;
                try
                {
                    switch (action)
                    {
                        case SlaBreachAction.AutoApprove:
                        {
                            var subject = await subjects.LoadAsync(instance.SubjectType, instance.SubjectId, ct);
                            instance.AutoApprove(task.Id, "Auto-approved after SLA breach.", subject, now);
                            break;
                        }
                        case SlaBreachAction.AutoReject:
                        {
                            var subject = await subjects.LoadAsync(instance.SubjectType, instance.SubjectId, ct);
                            instance.MarkSlaNotified(task.Id);
                            instance.Reject(task.AssigneeUserId, "System", "Auto-rejected after SLA breach.", subject, now);
                            break;
                        }
                        case SlaBreachAction.Escalate when stepDef?.EscalateToType is not null:
                        {
                            var targets = await resolver.ResolveAsync(stepDef.EscalateToType.Value, stepDef.EscalateToValue, instance.SubjectEmployeeId ?? instance.InitiatorEmployeeId, instance.InitiatorUserId, ct, instance.SubjectLegalEntityId);
                            var target = targets.FirstOrDefault(t => t.UserId != task.AssigneeUserId);
                            if (target is not null) instance.Escalate(task.Id, target.UserId, now, stepDef.SlaHours);
                            else instance.MarkSlaNotified(task.Id);
                            break;
                        }
                        default:
                            instance.MarkSlaNotified(task.Id);
                            await notifications.NotifyAsync(new NotificationRequest(instance.TenantId, [task.AssigneeUserId], "workflow.sla_breached",
                                new Dictionary<string, string> { ["title"] = instance.SubjectTitle, ["step"] = task.StepName }, $"/approvals/{instance.Id}"), ct);
                            break;
                    }
                    processed++;
                }
                catch (DomainException ex)
                {
                    logger.LogWarning(ex, "SLA processing failed for workflow {InstanceId}", instance.Id);
                    instance.MarkSlaNotified(task.Id);
                }
            }
        }
        return processed;
    }

    private async Task<(WorkflowInstance, IWorkflowSubject)> LoadAsync(Guid instanceId, CancellationToken ct)
    {
        var instance = await instances.FirstOrDefaultAsync(new InstanceWithDetailsSpec(instanceId), ct) ?? throw new NotFoundException("Workflow", instanceId);
        var subject = await subjects.LoadAsync(instance.SubjectType, instance.SubjectId, ct);
        return (instance, subject);
    }

    private bool SafeBool(string expression, IReadOnlyDictionary<string, object?> context)
    {
        try { return evaluator.EvaluateBoolean(expression, context); }
        catch (DomainException ex)
        {
            logger.LogWarning("Workflow condition '{Expression}' failed: {Message}", expression, ex.Message);
            return false;
        }
    }
}

internal sealed class ActiveDefinitionsSpec : Specification<WorkflowDefinition>
{
    public ActiveDefinitionsSpec(string subjectType) : base(d => d.IsActive && d.SubjectType == subjectType) => Include(nameof(WorkflowDefinition.Steps));
}

internal sealed class DefinitionWithStepsSpec : Specification<WorkflowDefinition>
{
    public DefinitionWithStepsSpec(Guid id) : base(d => d.Id == id) { Include(nameof(WorkflowDefinition.Steps)); ReadOnly(); }
}

internal sealed class InstanceWithDetailsSpec : Specification<WorkflowInstance>
{
    public InstanceWithDetailsSpec(Guid id) : base(i => i.Id == id) { Include(nameof(WorkflowInstance.Tasks)); Include(nameof(WorkflowInstance.History)); SplitQuery(); }
}

internal sealed class InstanceBySubjectSpec : Specification<WorkflowInstance>
{
    public InstanceBySubjectSpec(string type, Guid subjectId) : base(i => i.SubjectType == type && i.SubjectId == subjectId)
    {
        Include(nameof(WorkflowInstance.Tasks)); Include(nameof(WorkflowInstance.History)); ApplyOrderByDescending(i => i.SubmittedAt); SplitQuery();
    }
}

internal sealed class BreachedInstancesSpec : Specification<WorkflowInstance>
{
    public BreachedInstancesSpec(DateTime now) : base(i =>
        (i.Status == WorkflowStatus.InProgress || i.Status == WorkflowStatus.Submitted) &&
        i.Tasks.Any(t => t.Status == WorkflowTaskStatus.Pending && t.DueAt < now && !t.SlaBreachNotified))
    {
        Include(nameof(WorkflowInstance.Tasks)); Include(nameof(WorkflowInstance.History)); ApplyPaging(0, 200); SplitQuery();
    }
}
