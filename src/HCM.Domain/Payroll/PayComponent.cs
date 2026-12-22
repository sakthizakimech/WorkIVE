using HCM.Domain.Common;

namespace HCM.Domain.Payroll;

public enum PayComponentType { Earning = 0, Deduction = 1, EmployerContribution = 2, Information = 3 }
public enum CalculationMethod { Fixed = 0, Formula = 1, PercentOfComponent = 2, Attendance = 3, Input = 4 }
public enum RoundingRule { None = 0, Nearest = 1, Up = 2, Down = 3 }

/// <summary>
/// Earning/deduction definition. Formula variables include component codes (e.g. BASIC), WORKING_DAYS, PAID_DAYS,
/// LOP_DAYS, OT_HOURS, OT_HOURS_WEEKEND, OT_HOURS_HOLIDAY, GROSS, YEARS_OF_SERVICE.
/// </summary>
public sealed class PayComponent : TenantEntity, IAggregateRoot
{
    private PayComponent() { }

    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public PayComponentType Type { get; private set; }
    public CalculationMethod Method { get; private set; }
    public string? Formula { get; private set; }
    public string? BaseComponentCode { get; private set; }
    public decimal? Percentage { get; private set; }
    public bool IsTaxable { get; private set; } = true;
    public bool IsRecurring { get; private set; } = true;
    /// <summary>Prorated by paid days / working days when the employee did not work the full period.</summary>
    public bool IsProrated { get; private set; } = true;
    public bool CountsForGratuity { get; private set; }
    public bool CountsForSocialSecurity { get; private set; }
    public bool ShowOnPayslip { get; private set; } = true;
    public int PayslipOrder { get; private set; }
    public int CalculationOrder { get; private set; }
    public RoundingRule Rounding { get; private set; } = RoundingRule.Nearest;
    public int RoundingDecimals { get; private set; } = 2;
    public string? GlAccount { get; private set; }
    public string? CountryCode { get; private set; }
    public bool IsSystem { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static PayComponent Create(Guid tenantId, string code, LocalizedText name, PayComponentType type, CalculationMethod method,
        string? formula = null, string? baseComponent = null, decimal? percentage = null, int calcOrder = 100, int payslipOrder = 100, bool isSystem = false)
    {
        Rule.Ensure(method != CalculationMethod.Formula || !string.IsNullOrWhiteSpace(formula), "formula_required", "Formula is required.");
        Rule.Ensure(method != CalculationMethod.PercentOfComponent || (baseComponent is not null && percentage is not null),
            "percent_config", "Base component and percentage are required.");
        var normalized = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant();
        Rule.Ensure(normalized.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'), "invalid_code", "Component code may only contain letters, digits and underscores.");
        return new PayComponent
        {
            TenantId = tenantId, Code = normalized, Name = name, Type = type, Method = method, Formula = formula,
            BaseComponentCode = baseComponent?.ToUpperInvariant(), Percentage = percentage, CalculationOrder = calcOrder,
            PayslipOrder = payslipOrder, IsSystem = isSystem
        };
    }

    public void Configure(bool taxable, bool recurring, bool prorated, bool gratuity, bool socialSecurity, bool showOnPayslip,
        RoundingRule rounding, int roundingDecimals, string? glAccount, string? countryCode)
    {
        IsTaxable = taxable;
        IsRecurring = recurring;
        IsProrated = prorated;
        CountsForGratuity = gratuity;
        CountsForSocialSecurity = socialSecurity;
        ShowOnPayslip = showOnPayslip;
        Rounding = rounding;
        RoundingDecimals = roundingDecimals;
        GlAccount = glAccount;
        CountryCode = countryCode;
    }

    public void ReplaceFormula(string formula)
    {
        Rule.Ensure(Method == CalculationMethod.Formula, "formula_required", "The component is not calculated by a formula.");
        Formula = Guard.NotEmpty(formula, nameof(formula), 4000);
    }

    public void UpdateCalculation(LocalizedText name, CalculationMethod method, string? formula, string? baseComponent, decimal? percentage,
        int calcOrder, int payslipOrder, bool isActive)
    {
        Rule.Ensure(method != CalculationMethod.Formula || !string.IsNullOrWhiteSpace(formula), "formula_required", "Formula is required.");
        Name = name;
        Method = method;
        Formula = formula;
        BaseComponentCode = baseComponent?.ToUpperInvariant();
        Percentage = percentage;
        CalculationOrder = calcOrder;
        PayslipOrder = payslipOrder;
        IsActive = isActive;
    }

    public decimal ApplyRounding(decimal value) => Rounding switch
    {
        RoundingRule.Nearest => Math.Round(value, RoundingDecimals, MidpointRounding.AwayFromZero),
        RoundingRule.Up => Math.Ceiling(value * Pow10(RoundingDecimals)) / Pow10(RoundingDecimals),
        RoundingRule.Down => Math.Floor(value * Pow10(RoundingDecimals)) / Pow10(RoundingDecimals),
        _ => value
    };

    private static decimal Pow10(int n) { decimal r = 1; for (var i = 0; i < n; i++) r *= 10; return r; }
}

public sealed class SalaryStructureLine : TenantEntity
{
    private SalaryStructureLine() { }
    internal SalaryStructureLine(Guid tenantId, string componentCode, decimal? amount, string? formula)
    {
        TenantId = tenantId;
        ComponentCode = componentCode.ToUpperInvariant();
        DefaultAmount = amount;
        Formula = formula;
    }
    public Guid SalaryStructureId { get; private set; }
    public string ComponentCode { get; private set; } = default!;
    public decimal? DefaultAmount { get; private set; }
    /// <summary>Formula evaluated against CTC/GROSS to split a package (e.g. "GROSS * 0.6").</summary>
    public string? Formula { get; private set; }
}

/// <summary>Template salary package per grade/legal entity.</summary>
public sealed class SalaryStructure : TenantEntity, IAggregateRoot
{
    private readonly List<SalaryStructureLine> _lines = [];
    private SalaryStructure() { }

    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public Guid? LegalEntityId { get; private set; }
    public Guid? GradeId { get; private set; }
    public string Currency { get; private set; } = default!;
    public bool IsActive { get; private set; } = true;
    public IReadOnlyCollection<SalaryStructureLine> Lines => _lines.AsReadOnly();

    public static SalaryStructure Create(Guid tenantId, string code, string name, string currency, Guid? legalEntityId, Guid? gradeId) =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 30).ToUpperInvariant(), Name = Guard.NotEmpty(name, nameof(name)), Currency = currency.ToUpperInvariant(), LegalEntityId = legalEntityId, GradeId = gradeId };

    public void SetLines(IEnumerable<(string Code, decimal? Amount, string? Formula)> lines)
    {
        var list = lines.ToList();
        Rule.Ensure(list.Select(l => l.Code.ToUpperInvariant()).Distinct().Count() == list.Count, "duplicate_component", "Components must be unique.");
        Rule.Ensure(list.All(l => l.Amount is not null || !string.IsNullOrWhiteSpace(l.Formula)), "line_value", "Each line needs an amount or a formula.");
        _lines.Clear();
        foreach (var l in list) _lines.Add(new SalaryStructureLine(TenantId, l.Code, l.Amount, l.Formula));
    }

    public void Update(string name, Guid? legalEntityId, Guid? gradeId, bool isActive)
    {
        Name = Guard.NotEmpty(name, nameof(name));
        LegalEntityId = legalEntityId;
        GradeId = gradeId;
        IsActive = isActive;
    }
}
