using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Rules;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Workflow;

// ---------------- DTOs ----------------
public sealed record InboxItemDto(Guid InstanceId, Guid TaskId, string SubjectType, Guid SubjectId, string Title, string? Summary,
    string? InitiatorName, Guid InitiatorUserId, DateTime SubmittedAt, string StepName, int Sequence, int TotalSequences, DateTime? DueAt, bool IsOverdue, bool RequireComment);

public sealed record WorkflowTaskDto(Guid Id, int Sequence, int Lane, string StepName, Guid AssigneeUserId, string? AssigneeName, WorkflowTaskStatus Status, DateTime? DueAt, DateTime? ActedAt, string? Comment);
public sealed record WorkflowHistoryDto(WorkflowAction Action, string? UserName, string? Comment, int? Sequence, DateTime At, List<Guid> Attachments);
public sealed record WorkflowInstanceDto(Guid Id, string SubjectType, Guid SubjectId, string Title, string? Summary, WorkflowStatus Status, int CurrentSequence,
    int TotalSequences, DateTime SubmittedAt, DateTime? CompletedAt, Guid InitiatorUserId, IReadOnlyList<WorkflowTaskDto> Tasks, IReadOnlyList<WorkflowHistoryDto> History,
    bool CanAct, bool CanCancel, bool CanResubmit);

public sealed record WorkflowStepDto(Guid? Id, int Sequence, string Name, ApproverType ApproverType, string? ApproverValue, ApprovalMode Mode, string? Condition,
    int? SlaHours, SlaBreachAction SlaAction, ApproverType? EscalateToType, string? EscalateToValue, bool AllowDelegation, bool SkipIfApproverIsInitiator, bool RequireComment, string? NodeId);

public sealed record WorkflowDefinitionDto(Guid Id, string Code, string Name, string SubjectType, int Version, bool IsActive, int Priority, string? TriggerCondition,
    bool AutoApproveWhenNoApprover, bool AllowCancelByInitiator, string DesignerJson, IReadOnlyList<WorkflowStepDto> Steps);

public sealed record DelegationDto(Guid Id, Guid FromUserId, Guid ToUserId, string? ToUserName, DateTime StartsAt, DateTime EndsAt, List<string> SubjectTypes, string? Reason, bool IsActive);

// ---------------- Inbox ----------------
[Authenticated, RequireModule(Modules.Workflow)]
public sealed record GetApprovalInboxQuery(string? SubjectType, string? Cursor, int Take = 20) : IQuery<CursorPage<InboxItemDto>>;

internal sealed class GetApprovalInboxHandler(IReadStore db, ICurrentUser user, IClock clock, IUserDirectory users) : IRequestHandler<GetApprovalInboxQuery, CursorPage<InboxItemDto>>
{
    public async Task<CursorPage<InboxItemDto>> Handle(GetApprovalInboxQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var take = Math.Clamp(q.Take, 1, 100);
        var query = from t in db.Query<WorkflowTask>()
                    join i in db.Query<WorkflowInstance>() on t.WorkflowInstanceId equals i.Id
                    where t.AssigneeUserId == me && t.Status == WorkflowTaskStatus.Pending
                    select new { t, i };
        if (!string.IsNullOrEmpty(q.SubjectType)) query = query.Where(x => x.i.SubjectType == q.SubjectType);
        if (Cursor.Decode(q.Cursor) is { } c)
            query = query.Where(x => x.i.SubmittedAt < c.SortKey || (x.i.SubmittedAt == c.SortKey && x.t.Id.CompareTo(c.Id) < 0));
        var rows = await query.OrderByDescending(x => x.i.SubmittedAt).ThenByDescending(x => x.t.Id).Take(take + 1).ToListAsync(ct);
        var initiators = (await users.GetManyAsync(rows.Select(r => r.i.InitiatorUserId).Distinct(), ct)).ToDictionary(u => u.UserId, u => u.DisplayName);
        var now = clock.UtcNow;
        var items = rows.Take(take).Select(x => new InboxItemDto(x.i.Id, x.t.Id, x.i.SubjectType, x.i.SubjectId, x.i.SubjectTitle, x.i.SubjectSummary,
            initiators.GetValueOrDefault(x.i.InitiatorUserId), x.i.InitiatorUserId, x.i.SubmittedAt, x.t.StepName, x.t.Sequence, x.i.TotalSequences,
            x.t.DueAt, x.t.DueAt < now, x.t.RequireComment)).ToList();
        var last = rows.Take(take).LastOrDefault();
        return new CursorPage<InboxItemDto>(items, rows.Count > take && last is not null ? Cursor.Encode(last.i.SubmittedAt, last.t.Id) : null, rows.Count > take);
    }
}

[Authenticated]
public sealed record GetInboxCountQuery : IQuery<int>;

internal sealed class GetInboxCountHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetInboxCountQuery, int>
{
    public Task<int> Handle(GetInboxCountQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        return db.Query<WorkflowTask>().CountAsync(t => t.AssigneeUserId == me && t.Status == WorkflowTaskStatus.Pending, ct);
    }
}

/// <summary>Requests the current user initiated (any subject type).</summary>
[Authenticated]
public sealed record GetMyRequestsQuery(WorkflowStatus? Status, string? Cursor, int Take = 20) : IQuery<CursorPage<WorkflowInstanceSummaryDto>>;
public sealed record WorkflowInstanceSummaryDto(Guid Id, string SubjectType, Guid SubjectId, string Title, string? Summary, WorkflowStatus Status, DateTime SubmittedAt, DateTime? CompletedAt, int CurrentSequence, int TotalSequences);

internal sealed class GetMyRequestsHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyRequestsQuery, CursorPage<WorkflowInstanceSummaryDto>>
{
    public async Task<CursorPage<WorkflowInstanceSummaryDto>> Handle(GetMyRequestsQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var take = Math.Clamp(q.Take, 1, 100);
        var query = db.Query<WorkflowInstance>().Where(i => i.InitiatorUserId == me);
        if (q.Status is not null) query = query.Where(i => i.Status == q.Status);
        if (Cursor.Decode(q.Cursor) is { } c) query = query.Where(i => i.SubmittedAt < c.SortKey || (i.SubmittedAt == c.SortKey && i.Id.CompareTo(c.Id) < 0));
        var rows = await query.OrderByDescending(i => i.SubmittedAt).ThenByDescending(i => i.Id).Take(take + 1)
            .Select(i => new WorkflowInstanceSummaryDto(i.Id, i.SubjectType, i.SubjectId, i.SubjectTitle, i.SubjectSummary, i.Status, i.SubmittedAt, i.CompletedAt, i.CurrentSequence, i.TotalSequences))
            .ToListAsync(ct);
        var page = rows.Take(take).ToList();
        return new CursorPage<WorkflowInstanceSummaryDto>(page, rows.Count > take ? Cursor.Encode(page[^1].SubmittedAt, page[^1].Id) : null, rows.Count > take);
    }
}

[Authenticated]
public sealed record GetWorkflowInstanceQuery(Guid? InstanceId, string? SubjectType = null, Guid? SubjectId = null) : IQuery<WorkflowInstanceDto>;

internal sealed class GetWorkflowInstanceHandler(IReadStore db, ICurrentUser user, IAccessService access, IUserDirectory users) : IRequestHandler<GetWorkflowInstanceQuery, WorkflowInstanceDto>
{
    public async Task<WorkflowInstanceDto> Handle(GetWorkflowInstanceQuery q, CancellationToken ct)
    {
        var query = db.Query<WorkflowInstance>().Include(i => i.Tasks).Include(i => i.History);
        var instance = q.InstanceId is not null
            ? await query.FirstOrDefaultAsync(i => i.Id == q.InstanceId, ct)
            : await query.Where(i => i.SubjectType == q.SubjectType && i.SubjectId == q.SubjectId).OrderByDescending(i => i.SubmittedAt).FirstOrDefaultAsync(ct);
        if (instance is null) throw new NotFoundException("Workflow", (object?)q.InstanceId ?? q.SubjectId!);
        var me = user.RequireUserId();
        var participant = instance.InitiatorUserId == me || instance.Tasks.Any(t => t.AssigneeUserId == me || t.DelegatedFromUserId == me);
        if (!participant && !await access.HasPermissionAsync(Permissions.Workflow.ViewAll, ct))
            throw new ForbiddenException("You are not a participant in this request.");
        var names = (await users.GetManyAsync(instance.Tasks.Select(t => t.AssigneeUserId).Distinct(), ct)).ToDictionary(u => u.UserId, u => u.DisplayName);
        return new WorkflowInstanceDto(instance.Id, instance.SubjectType, instance.SubjectId, instance.SubjectTitle, instance.SubjectSummary, instance.Status,
            instance.CurrentSequence, instance.TotalSequences, instance.SubmittedAt, instance.CompletedAt, instance.InitiatorUserId,
            instance.Tasks.OrderBy(t => t.Sequence).ThenBy(t => t.Lane).Select(t => new WorkflowTaskDto(t.Id, t.Sequence, t.Lane, t.StepName, t.AssigneeUserId,
                names.GetValueOrDefault(t.AssigneeUserId), t.Status, t.DueAt, t.ActedAt, t.Comment)).ToList(),
            instance.History.Select(h => new WorkflowHistoryDto(h.Action, h.UserName, h.Comment, h.Sequence, h.At, h.AttachmentFileIds)).ToList(),
            CanAct: instance.IsOpen && instance.Tasks.Any(t => t.IsPending && t.AssigneeUserId == me),
            CanCancel: (instance.IsOpen || instance.Status == WorkflowStatus.Returned) && instance.InitiatorUserId == me,
            CanResubmit: instance.Status == WorkflowStatus.Returned && instance.InitiatorUserId == me);
    }
}

// ---------------- Actions ----------------
public enum WorkflowDecision { Approve, Reject, Return, Resubmit, Cancel }

[Authenticated]
public sealed record DecideWorkflowCommand(Guid InstanceId, WorkflowDecision Decision, string? Comment, List<Guid>? Attachments) : ICommand;

public sealed class DecideWorkflowValidator : AbstractValidator<DecideWorkflowCommand>
{
    public DecideWorkflowValidator()
    {
        RuleFor(x => x.Comment).NotEmpty().When(x => x.Decision is WorkflowDecision.Reject or WorkflowDecision.Return)
            .WithMessage("A comment is required to reject or return a request.");
        RuleFor(x => x.Comment).MaximumLength(2000);
    }
}

internal sealed class DecideWorkflowHandler(IWorkflowEngine engine) : IRequestHandler<DecideWorkflowCommand>
{
    public Task Handle(DecideWorkflowCommand c, CancellationToken ct) => c.Decision switch
    {
        WorkflowDecision.Approve => engine.ApproveAsync(c.InstanceId, c.Comment, c.Attachments, ct),
        WorkflowDecision.Reject => engine.RejectAsync(c.InstanceId, c.Comment!, ct),
        WorkflowDecision.Return => engine.ReturnAsync(c.InstanceId, c.Comment!, ct),
        WorkflowDecision.Resubmit => engine.ResubmitAsync(c.InstanceId, c.Comment, ct),
        WorkflowDecision.Cancel => engine.CancelAsync(c.InstanceId, c.Comment, ct),
        _ => throw new DomainException("Unknown decision.")
    };
}

/// <summary>Approve or reject many tasks at once (bulk approve in inbox).</summary>
[Authenticated]
public sealed record BulkDecideCommand(IReadOnlyList<Guid> InstanceIds, WorkflowDecision Decision, string? Comment) : ICommand<BulkDecideResult>;
public sealed record BulkDecideResult(int Succeeded, IReadOnlyList<string> Errors);

internal sealed class BulkDecideHandler(IWorkflowEngine engine) : IRequestHandler<BulkDecideCommand, BulkDecideResult>
{
    public async Task<BulkDecideResult> Handle(BulkDecideCommand c, CancellationToken ct)
    {
        if (c.Decision is not (WorkflowDecision.Approve or WorkflowDecision.Reject)) throw new DomainException("Bulk actions support approve or reject only.");
        if (c.Decision == WorkflowDecision.Reject && string.IsNullOrWhiteSpace(c.Comment)) throw new DomainException("A comment is required to reject.");
        var ok = 0;
        var errors = new List<string>();
        foreach (var id in c.InstanceIds.Distinct().Take(100))
        {
            try
            {
                if (c.Decision == WorkflowDecision.Approve) await engine.ApproveAsync(id, c.Comment, null, ct);
                else await engine.RejectAsync(id, c.Comment!, ct);
                ok++;
            }
            catch (DomainException ex) { errors.Add($"{id}: {ex.Message}"); }
        }
        return new BulkDecideResult(ok, errors);
    }
}

[Authenticated]
public sealed record DelegateTaskCommand(Guid InstanceId, Guid ToUserId, string? Comment) : ICommand;
internal sealed class DelegateTaskHandler(IWorkflowEngine engine) : IRequestHandler<DelegateTaskCommand>
{
    public Task Handle(DelegateTaskCommand c, CancellationToken ct) => engine.DelegateAsync(c.InstanceId, c.ToUserId, c.Comment, ct);
}

[Authenticated]
public sealed record AddWorkflowCommentCommand(Guid InstanceId, string Comment, List<Guid>? Attachments) : ICommand;
public sealed class AddWorkflowCommentValidator : AbstractValidator<AddWorkflowCommentCommand>
{
    public AddWorkflowCommentValidator() => RuleFor(x => x.Comment).NotEmpty().MaximumLength(4000);
}
internal sealed class AddWorkflowCommentHandler(IWorkflowEngine engine) : IRequestHandler<AddWorkflowCommentCommand>
{
    public Task Handle(AddWorkflowCommentCommand c, CancellationToken ct) => engine.CommentAsync(c.InstanceId, c.Comment, c.Attachments, ct);
}

// ---------------- Definitions (designer) ----------------
[RequirePermission(Permissions.Workflow.Design)]
public sealed record ListWorkflowDefinitionsQuery(string? SubjectType) : IQuery<IReadOnlyList<WorkflowDefinitionDto>>;

internal sealed class ListWorkflowDefinitionsHandler(IReadStore db) : IRequestHandler<ListWorkflowDefinitionsQuery, IReadOnlyList<WorkflowDefinitionDto>>
{
    public async Task<IReadOnlyList<WorkflowDefinitionDto>> Handle(ListWorkflowDefinitionsQuery q, CancellationToken ct)
    {
        var query = db.Query<WorkflowDefinition>().Include(d => d.Steps).AsQueryable();
        if (!string.IsNullOrEmpty(q.SubjectType)) query = query.Where(d => d.SubjectType == q.SubjectType);
        var list = await query.OrderBy(d => d.SubjectType).ThenByDescending(d => d.Priority).ToListAsync(ct);
        return list.Select(WorkflowMapping.ToDto).ToList();
    }
}

[RequirePermission(Permissions.Workflow.Design)]
public sealed record GetWorkflowDefinitionQuery(Guid Id) : IQuery<WorkflowDefinitionDto>;
internal sealed class GetWorkflowDefinitionHandler(IReadStore db) : IRequestHandler<GetWorkflowDefinitionQuery, WorkflowDefinitionDto>
{
    public async Task<WorkflowDefinitionDto> Handle(GetWorkflowDefinitionQuery q, CancellationToken ct) =>
        WorkflowMapping.ToDto(await db.Query<WorkflowDefinition>().Include(d => d.Steps).FirstOrDefaultAsync(d => d.Id == q.Id, ct)
                              ?? throw new NotFoundException("WorkflowDefinition", q.Id));
}

[RequirePermission(Permissions.Workflow.Design), RequireModule(Modules.Workflow)]
public sealed record SaveWorkflowDefinitionCommand(Guid? Id, string Code, string Name, string SubjectType, int Priority, string? TriggerCondition,
    bool AutoApproveWhenNoApprover, bool AllowCancelByInitiator, bool IsActive, string DesignerJson, IReadOnlyList<WorkflowStepDto> Steps) : ICommand<Guid>;

public sealed class SaveWorkflowDefinitionValidator : AbstractValidator<SaveWorkflowDefinitionCommand>
{
    public SaveWorkflowDefinitionValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[A-Za-z0-9_-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.SubjectType).Must(s => WorkflowSubjectTypes.All.Contains(s)).WithMessage("Unknown subject type.");
        RuleFor(x => x.Steps).NotEmpty();
        RuleFor(x => x.TriggerCondition).Must(BeValidExpression!).When(x => !string.IsNullOrWhiteSpace(x.TriggerCondition)).WithMessage("Invalid trigger condition.");
        RuleForEach(x => x.Steps).ChildRules(s =>
        {
            s.RuleFor(x => x.Name).NotEmpty();
            s.RuleFor(x => x.Sequence).GreaterThan(0);
            s.RuleFor(x => x.Condition).Must(BeValidExpression!).When(x => !string.IsNullOrWhiteSpace(x.Condition)).WithMessage("Invalid step condition.");
        });
    }

    private static bool BeValidExpression(string expression) => ExpressionEvaluator.Validate(expression) is null;
}

internal sealed class SaveWorkflowDefinitionHandler(IRepository<WorkflowDefinition> repo, ITenantContext tenant) : IRequestHandler<SaveWorkflowDefinitionCommand, Guid>
{
    public async Task<Guid> Handle(SaveWorkflowDefinitionCommand c, CancellationToken ct)
    {
        WorkflowDefinition def;
        if (c.Id is null)
        {
            if (await repo.AnyAsync(d => d.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Workflow code '{c.Code}' already exists.");
            def = WorkflowDefinition.Create(tenant.RequireTenantId(), c.Code, c.Name, c.SubjectType, c.Priority, c.TriggerCondition);
            await repo.AddAsync(def, ct);
        }
        else
        {
            def = await repo.FirstOrDefaultAsync(new DefinitionForEditSpec(c.Id.Value), ct) ?? throw new NotFoundException("WorkflowDefinition", c.Id);
        }
        def.Update(c.Name, c.Priority, c.TriggerCondition, c.AutoApproveWhenNoApprover, c.AllowCancelByInitiator, c.IsActive);
        def.DefineSteps(c.Steps.Select(s => new WorkflowStepInput(s.Sequence, s.Name, s.ApproverType, s.ApproverValue, s.Mode, s.Condition, s.SlaHours, s.SlaAction,
            s.EscalateToType, s.EscalateToValue, s.AllowDelegation, s.SkipIfApproverIsInitiator, s.RequireComment, s.NodeId)), c.DesignerJson);
        return def.Id;
    }
}

internal sealed class DefinitionForEditSpec : Specification<WorkflowDefinition>
{
    public DefinitionForEditSpec(Guid id) : base(d => d.Id == id) => Include(nameof(WorkflowDefinition.Steps));
}

[RequirePermission(Permissions.Workflow.Design)]
public sealed record DeleteWorkflowDefinitionCommand(Guid Id) : ICommand;
internal sealed class DeleteWorkflowDefinitionHandler(IRepository<WorkflowDefinition> repo, IReadStore db) : IRequestHandler<DeleteWorkflowDefinitionCommand>
{
    public async Task Handle(DeleteWorkflowDefinitionCommand c, CancellationToken ct)
    {
        var def = await repo.GetRequiredAsync(c.Id, ct);
        if (await db.Query<WorkflowInstance>().AnyAsync(i => i.WorkflowDefinitionId == c.Id && (i.Status == WorkflowStatus.InProgress || i.Status == WorkflowStatus.Submitted), ct))
            throw new ConflictException("This workflow has open requests. Deactivate it instead.");
        repo.Remove(def);
    }
}

/// <summary>Dry-run: resolves the approvers a request would get for a given employee and context.</summary>
[RequirePermission(Permissions.Workflow.Design)]
public sealed record PreviewWorkflowQuery(Guid DefinitionId, Guid EmployeeId, Dictionary<string, object?> Context) : IQuery<IReadOnlyList<PreviewStepDto>>;
public sealed record PreviewStepDto(int Sequence, string Name, bool Skipped, IReadOnlyList<ResolvedApprover> Approvers);

internal sealed class PreviewWorkflowHandler(IReadStore db, IApproverResolver resolver, IExpressionEvaluator evaluator, ICurrentUser user) : IRequestHandler<PreviewWorkflowQuery, IReadOnlyList<PreviewStepDto>>
{
    public async Task<IReadOnlyList<PreviewStepDto>> Handle(PreviewWorkflowQuery q, CancellationToken ct)
    {
        var def = await db.Query<WorkflowDefinition>().Include(d => d.Steps).FirstOrDefaultAsync(d => d.Id == q.DefinitionId, ct)
                  ?? throw new NotFoundException("WorkflowDefinition", q.DefinitionId);
        var result = new List<PreviewStepDto>();
        foreach (var s in def.Steps)
        {
            var skipped = !string.IsNullOrWhiteSpace(s.Condition) && !evaluator.EvaluateBoolean(s.Condition!, q.Context);
            var approvers = skipped ? [] : await resolver.ResolveAsync(s.ApproverType, s.ApproverValue, q.EmployeeId, user.RequireUserId(), ct);
            result.Add(new PreviewStepDto(s.Sequence, s.Name, skipped, approvers));
        }
        return result;
    }
}

// ---------------- Delegations ----------------
[Authenticated]
public sealed record ListMyDelegationsQuery : IQuery<IReadOnlyList<DelegationDto>>;
internal sealed class ListMyDelegationsHandler(IReadStore db, ICurrentUser user, IUserDirectory users) : IRequestHandler<ListMyDelegationsQuery, IReadOnlyList<DelegationDto>>
{
    public async Task<IReadOnlyList<DelegationDto>> Handle(ListMyDelegationsQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var list = await db.Query<ApprovalDelegation>().Where(d => d.FromUserId == me || d.ToUserId == me).OrderByDescending(d => d.StartsAt).ToListAsync(ct);
        var names = (await users.GetManyAsync(list.Select(d => d.ToUserId), ct)).ToDictionary(u => u.UserId, u => u.DisplayName);
        return list.Select(d => new DelegationDto(d.Id, d.FromUserId, d.ToUserId, names.GetValueOrDefault(d.ToUserId), d.StartsAt, d.EndsAt, d.SubjectTypes, d.Reason, d.IsActive)).ToList();
    }
}

[Authenticated]
public sealed record CreateDelegationCommand(Guid ToUserId, DateTime StartsAt, DateTime EndsAt, List<string>? SubjectTypes, string? Reason) : ICommand<Guid>;
internal sealed class CreateDelegationHandler(IRepository<ApprovalDelegation> repo, ICurrentUser user, ITenantContext tenant) : IRequestHandler<CreateDelegationCommand, Guid>
{
    public async Task<Guid> Handle(CreateDelegationCommand c, CancellationToken ct)
    {
        var d = ApprovalDelegation.Create(tenant.RequireTenantId(), user.RequireUserId(), c.ToUserId, c.StartsAt, c.EndsAt, c.SubjectTypes, c.Reason);
        await repo.AddAsync(d, ct);
        return d.Id;
    }
}

[Authenticated]
public sealed record RevokeDelegationCommand(Guid Id) : ICommand;
internal sealed class RevokeDelegationHandler(IRepository<ApprovalDelegation> repo, ICurrentUser user) : IRequestHandler<RevokeDelegationCommand>
{
    public async Task Handle(RevokeDelegationCommand c, CancellationToken ct)
    {
        var d = await repo.GetRequiredAsync(c.Id, ct);
        if (d.FromUserId != user.RequireUserId()) throw new ForbiddenException();
        d.Revoke();
    }
}

internal static class WorkflowMapping
{
    public static WorkflowDefinitionDto ToDto(WorkflowDefinition d) => new(d.Id, d.Code, d.Name, d.SubjectType, d.Version, d.IsActive, d.Priority, d.TriggerCondition,
        d.AutoApproveWhenNoApprover, d.AllowCancelByInitiator, d.DesignerJson,
        d.Steps.Select(s => new WorkflowStepDto(s.Id, s.Sequence, s.Name, s.ApproverType, s.ApproverValue, s.Mode, s.Condition, s.SlaHours, s.SlaAction,
            s.EscalateToType, s.EscalateToValue, s.AllowDelegation, s.SkipIfApproverIsInitiator, s.RequireComment, s.NodeId)).ToList());
}
