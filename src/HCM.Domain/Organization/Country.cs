using HCM.Domain.Common;

namespace HCM.Domain.Organization;

/// <summary>Global country metadata: formats, weekends, statutory settings and ID document types.</summary>
public sealed class Country : Entity, IAggregateRoot
{
    private Country() { }

    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string CurrencyCode { get; private set; } = default!;
    public string DefaultCulture { get; private set; } = "en";
    public string DefaultTimeZone { get; private set; } = "UTC";
    public string DateFormat { get; private set; } = "dd/MM/yyyy";
    public string PhoneCode { get; private set; } = default!;
    public List<DayOfWeek> WeekendDays { get; private set; } = [DayOfWeek.Saturday, DayOfWeek.Sunday];
    public List<string> IdDocumentTypes { get; private set; } = [];
    public List<string> AddressFormat { get; private set; } = ["line1", "line2", "city", "state", "postalCode"];
    public string? PayrollRuleCode { get; private set; }
    /// <summary>Statutory parameters (rates, ceilings, slabs) as JSON; resolved by the country payroll rule.</summary>
    public string StatutoryRulesJson { get; private set; } = "{}";
    public bool IsActive { get; private set; } = true;

    public static Country Create(string code, LocalizedText name, string currency, string phoneCode, string timeZone,
        string culture, IEnumerable<DayOfWeek> weekend, IEnumerable<string> idTypes, string? payrollRuleCode, string statutoryJson = "{}", string dateFormat = "dd/MM/yyyy") =>
        new()
        {
            Code = Guard.NotEmpty(code, nameof(code), 2).ToUpperInvariant(),
            Name = name,
            CurrencyCode = currency.ToUpperInvariant(),
            PhoneCode = phoneCode,
            DefaultTimeZone = timeZone,
            DefaultCulture = culture,
            WeekendDays = weekend.ToList(),
            IdDocumentTypes = idTypes.ToList(),
            PayrollRuleCode = payrollRuleCode,
            StatutoryRulesJson = statutoryJson,
            DateFormat = dateFormat
        };

    public void Update(LocalizedText name, string currency, string timeZone, string dateFormat, IEnumerable<DayOfWeek> weekend,
        IEnumerable<string> idTypes, string statutoryJson, bool isActive)
    {
        Name = name;
        CurrencyCode = currency.ToUpperInvariant();
        DefaultTimeZone = timeZone;
        DateFormat = dateFormat;
        WeekendDays = weekend.ToList();
        IdDocumentTypes = idTypes.ToList();
        StatutoryRulesJson = statutoryJson;
        IsActive = isActive;
    }

    /// <summary>Links the country to a built-in payroll rule; statutory settings are kept when they were already customised.</summary>
    /// <summary>Replaces the statutory settings, e.g. when shipped defaults change and the country still has the previous ones unedited.</summary>
    public void ReplaceStatutoryRules(string statutoryJson) => StatutoryRulesJson = string.IsNullOrWhiteSpace(statutoryJson) ? "{}" : statutoryJson;

    public void UsePayrollRule(string ruleCode, string defaultStatutoryJson)
    {
        PayrollRuleCode = ruleCode.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(StatutoryRulesJson) || StatutoryRulesJson.Trim() == "{}") StatutoryRulesJson = defaultStatutoryJson;
    }

    public bool IsWeekend(DateOnly date) => WeekendDays.Contains(date.DayOfWeek);
}

public sealed class ExchangeRate : Entity, IAggregateRoot
{
    private ExchangeRate() { }
    public string FromCurrency { get; private set; } = default!;
    public string ToCurrency { get; private set; } = default!;
    public decimal Rate { get; private set; }
    public DateOnly EffectiveDate { get; private set; }

    public static ExchangeRate Create(string from, string to, decimal rate, DateOnly date)
    {
        Rule.Ensure(rate > 0, "invalid_rate", "Exchange rate must be positive.");
        return new ExchangeRate { FromCurrency = from.ToUpperInvariant(), ToCurrency = to.ToUpperInvariant(), Rate = rate, EffectiveDate = date };
    }
}
