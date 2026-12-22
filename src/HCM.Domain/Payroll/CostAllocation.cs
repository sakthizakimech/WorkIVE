using HCM.Domain.Common;

namespace HCM.Domain.Payroll;

/// <summary>A share of an employee's cost: a cost centre and, optionally, dimension values (e.g. a project) that override the employee's own.</summary>
public sealed record CostSplit(Guid? CostCenterId, decimal Percent, List<Guid>? DimensionValues = null);

/// <summary>
/// How an employee's payroll cost is split across cost centres and dimensions from a date (e.g. 60% product, 40% services).
/// Without one, the whole cost goes to the employee's own cost centre and dimensions.
/// </summary>
public sealed class CostAllocation : TenantEntity, IAggregateRoot
{
    private CostAllocation() { }

    public Guid EmployeeId { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public List<CostSplit> Splits { get; private set; } = [];
    public string? Note { get; private set; }

    public static CostAllocation Create(Guid tenantId, Guid employeeId, DateOnly effectiveFrom, IReadOnlyList<CostSplit> splits, string? note)
    {
        Validate(splits);
        return new CostAllocation
        {
            TenantId = tenantId, EmployeeId = employeeId, EffectiveFrom = effectiveFrom, Note = note,
            Splits = splits.Select(s => s with { Percent = Math.Round(s.Percent, 4), DimensionValues = s.DimensionValues?.Distinct().ToList() }).ToList()
        };
    }

    public void End(DateOnly lastDay)
    {
        Rule.Ensure(lastDay >= EffectiveFrom.AddDays(-1), "invalid_period", "An allocation cannot end before it starts.");
        EffectiveTo = lastDay;
    }

    public bool IsEffectiveOn(DateOnly date) => EffectiveFrom <= date && (EffectiveTo is null || EffectiveTo >= date);

    public static void Validate(IReadOnlyList<CostSplit> splits)
    {
        Rule.Ensure(splits.Count is > 0 and <= 20, "invalid_allocation", "Give between 1 and 20 splits.");
        Rule.Ensure(splits.All(s => s.Percent > 0), "invalid_allocation", "Every split needs a share above 0%.");
        Rule.Ensure(Math.Abs(splits.Sum(s => s.Percent) - 100m) < 0.01m, "invalid_allocation", "The splits must add up to 100%.");
        Rule.Ensure(splits.All(s => s.CostCenterId is not null || s.DimensionValues is { Count: > 0 }), "invalid_allocation",
            "Every split needs a cost centre or a dimension value.");
    }

    /// <summary>Divides an amount by the splits; the last split takes the rounding remainder so the parts add up exactly.</summary>
    public static IReadOnlyList<decimal> Divide(decimal amount, IReadOnlyList<CostSplit> splits)
    {
        var parts = new List<decimal>();
        for (var i = 0; i < splits.Count; i++)
            parts.Add(i == splits.Count - 1 ? amount - parts.Sum() : Math.Round(amount * splits[i].Percent / 100m, 2, MidpointRounding.AwayFromZero));
        return parts;
    }
}

/// <summary>What a payroll journal line posts.</summary>
public enum GlAccountKind { Expense = 0, Deduction = 1, EmployerLiability = 2, NetPayable = 3 }

/// <summary>
/// The general-ledger account for a kind of payroll posting, per legal entity and/or pay component.
/// The most specific mapping wins: entity + component, component, entity, then the company default.
/// </summary>
public sealed class GlAccountMapping : TenantEntity, IAggregateRoot
{
    private GlAccountMapping() { }

    public Guid? LegalEntityId { get; private set; }
    public string? ComponentCode { get; private set; }
    public GlAccountKind Kind { get; private set; }
    public string Account { get; private set; } = default!;

    public static GlAccountMapping Create(Guid tenantId, Guid? legalEntityId, string? componentCode, GlAccountKind kind, string account) => new()
    {
        TenantId = tenantId, LegalEntityId = legalEntityId, ComponentCode = string.IsNullOrWhiteSpace(componentCode) ? null : componentCode.Trim().ToUpperInvariant(),
        Kind = kind, Account = Guard.NotEmpty(account, nameof(account), 50)
    };

    public void ChangeAccount(string account) => Account = Guard.NotEmpty(account, nameof(account), 50);

    /// <summary>Specificity rank of a mapping for a posting, or -1 when it does not apply.</summary>
    public int Match(Guid legalEntityId, string? componentCode, GlAccountKind kind)
    {
        if (Kind != kind) return -1;
        if (LegalEntityId is not null && LegalEntityId != legalEntityId) return -1;
        if (ComponentCode is not null && !string.Equals(ComponentCode, componentCode, StringComparison.OrdinalIgnoreCase)) return -1;
        return (ComponentCode is null ? 0 : 2) + (LegalEntityId is null ? 0 : 1);
    }
}
