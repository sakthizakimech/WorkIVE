using HCM.Domain.Common;

namespace HCM.Domain.Workflow;

/// <summary>A single approval step in the designer. Steps with the same Sequence run in parallel.</summary>
public sealed class WorkflowStepDefinition : TenantEntity
{
    private WorkflowStepDefinition() { }

    internal WorkflowStepDefinition(Guid tenantId, int sequence, string name, ApproverType approverType, string? approverValue,
        ApprovalMode mode, string? condition, int? slaHours, SlaBreachAction slaAction, ApproverType? escalateToType, string? escalateToValue,
        bool allowDelegation, bool skipIfApproverIsInitiator, bool requireComment, string? nodeId)
    {
        TenantId = tenantId;
        Sequence = Guard.Positive(sequence, nameof(sequence));
        Name = Guard.NotEmpty(name, nameof(name), 200);
        ApproverType = approverType;
        ApproverValue = approverValue;
        Mode = mode;
        Condition = condition;
        SlaHours = slaHours;
        SlaAction = slaAction;
        EscalateToType = escalateToType;
        EscalateToValue = escalateToValue;
        AllowDelegation = allowDelegation;
        SkipIfApproverIsInitiator = skipIfApproverIsInitiator;
        RequireComment = requireComment;
        NodeId = nodeId;
        Rule.Ensure(approverType is not (ApproverType.Role or ApproverType.UserGroup or ApproverType.SpecificUser or ApproverType.NthLevelManager)
                    || !string.IsNullOrWhiteSpace(approverValue), "approver_value", $"Step '{name}' requires an approver value.");
    }

    public Guid WorkflowDefinitionId { get; private set; }
    public int Sequence { get; private set; }
    public string Name { get; private set; } = default!;
    public ApproverType ApproverType { get; private set; }
    /// <summary>Role name, group id, user id or manager level depending on <see cref="ApproverType"/>.</summary>
    public string? ApproverValue { get; private set; }
    public ApprovalMode Mode { get; private set; }
    /// <summary>Optional boolean expression evaluated against the subject context; step is skipped when false.</summary>
    public string? Condition { get; private set; }
    public int? SlaHours { get; private set; }
    public SlaBreachAction SlaAction { get; private set; }
    public ApproverType? EscalateToType { get; private set; }
    public string? EscalateToValue { get; private set; }
    public bool AllowDelegation { get; private set; }
    public bool SkipIfApproverIsInitiator { get; private set; }
    public bool RequireComment { get; private set; }
    /// <summary>Designer node id for round-tripping the visual layout.</summary>
    public string? NodeId { get; private set; }
}

public sealed record WorkflowStepInput(
    int Sequence, string Name, ApproverType ApproverType, string? ApproverValue, ApprovalMode Mode, string? Condition,
    int? SlaHours, SlaBreachAction SlaAction, ApproverType? EscalateToType, string? EscalateToValue,
    bool AllowDelegation, bool SkipIfApproverIsInitiator, bool RequireComment, string? NodeId);

/// <summary>Versioned approval process configured in the visual designer.</summary>
public sealed class WorkflowDefinition : TenantEntity, IAggregateRoot
{
    private readonly List<WorkflowStepDefinition> _steps = [];
    private WorkflowDefinition() { }

    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string SubjectType { get; private set; } = default!;
    public int Version { get; private set; } = 1;
    public bool IsActive { get; private set; } = true;
    /// <summary>Higher priority definitions are evaluated first when several match a subject.</summary>
    public int Priority { get; private set; }
    /// <summary>Optional expression selecting when this definition applies (e.g. "days > 5").</summary>
    public string? TriggerCondition { get; private set; }
    /// <summary>Auto-approve when no step produces an approver.</summary>
    public bool AutoApproveWhenNoApprover { get; private set; } = true;
    public bool AllowCancelByInitiator { get; private set; } = true;
    /// <summary>Designer canvas (nodes/edges/positions) as JSON.</summary>
    public string DesignerJson { get; private set; } = "{}";
    public IReadOnlyCollection<WorkflowStepDefinition> Steps => _steps.OrderBy(s => s.Sequence).ToList().AsReadOnly();

    public static WorkflowDefinition Create(Guid tenantId, string code, string name, string subjectType, int priority = 0,
        string? triggerCondition = null)
    {
        Rule.Ensure(WorkflowSubjectTypes.All.Contains(subjectType), "unknown_subject", $"Unknown workflow subject type '{subjectType}'.");
        return new WorkflowDefinition
        {
            TenantId = tenantId,
            Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(),
            Name = Guard.NotEmpty(name, nameof(name), 200),
            SubjectType = subjectType,
            Priority = priority,
            TriggerCondition = triggerCondition
        };
    }

    public void Update(string name, int priority, string? triggerCondition, bool autoApproveWhenNoApprover, bool allowCancel, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name), 200);
        Priority = priority;
        TriggerCondition = triggerCondition;
        AutoApproveWhenNoApprover = autoApproveWhenNoApprover;
        AllowCancelByInitiator = allowCancel;
        IsActive = isActive;
    }

    /// <summary>Replaces all steps (designer save). Increments the version so running instances keep their snapshot.</summary>
    public void DefineSteps(IEnumerable<WorkflowStepInput> steps, string designerJson)
    {
        var list = steps.ToList();
        Rule.Ensure(list.Count > 0, "no_steps", "A workflow needs at least one step.");
        var sequences = list.Select(s => s.Sequence).Distinct().OrderBy(s => s).ToList();
        Rule.Ensure(sequences.First() == 1 && sequences.Last() == sequences.Count, "sequence_gap", "Step sequences must start at 1 and have no gaps.");
        _steps.Clear();
        foreach (var s in list)
            _steps.Add(new WorkflowStepDefinition(TenantId, s.Sequence, s.Name, s.ApproverType, s.ApproverValue, s.Mode, s.Condition,
                s.SlaHours, s.SlaAction, s.EscalateToType, s.EscalateToValue, s.AllowDelegation, s.SkipIfApproverIsInitiator, s.RequireComment, s.NodeId));
        DesignerJson = string.IsNullOrWhiteSpace(designerJson) ? "{}" : designerJson;
        Version++;
    }
}

/// <summary>Out-of-office delegation of approval tasks.</summary>
public sealed class ApprovalDelegation : TenantEntity, IAggregateRoot
{
    private ApprovalDelegation() { }
    public Guid FromUserId { get; private set; }
    public Guid ToUserId { get; private set; }
    public DateTime StartsAt { get; private set; }
    public DateTime EndsAt { get; private set; }
    public List<string> SubjectTypes { get; private set; } = [];
    public string? Reason { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static ApprovalDelegation Create(Guid tenantId, Guid from, Guid to, DateTime starts, DateTime ends, IEnumerable<string>? subjectTypes, string? reason)
    {
        Rule.Ensure(from != to, "self_delegation", "You cannot delegate to yourself.");
        Rule.Ensure(ends > starts, "invalid_period", "Delegation end must be after start.");
        return new ApprovalDelegation { TenantId = tenantId, FromUserId = from, ToUserId = to, StartsAt = starts, EndsAt = ends, SubjectTypes = subjectTypes?.ToList() ?? [], Reason = reason };
    }

    public bool AppliesTo(string subjectType, DateTime at) =>
        IsActive && at >= StartsAt && at <= EndsAt && (SubjectTypes.Count == 0 || SubjectTypes.Contains(subjectType));

    public void Revoke() => IsActive = false;
}
