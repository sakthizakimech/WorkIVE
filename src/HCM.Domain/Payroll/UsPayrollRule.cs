using static HCM.Domain.Payroll.StatutorySettings;

namespace HCM.Domain.Payroll;

/// <summary>
/// United States, 2026 defaults, monthly payroll:
/// federal income tax withheld by annualising the period's taxable pay, deducting the standard deduction and applying the brackets for a
/// single filer with no other W-4 adjustments; Social Security 6.2% each side up to the annual wage base; Medicare 1.45% each side plus
/// 0.9% additional employee Medicare on wages above 200,000 in the year; FUTA 0.6% on the first 7,000 (after the full state credit).
/// State income tax only where a flat rate is configured for the employee's state in <c>stateTaxRates</c>.
/// Employment is at will: there is no statutory severance.
/// </summary>
public sealed class UsPayrollRule : IPayrollCountryRule
{
    public string CountryCode => "US";
    public int? TaxYearStartMonth => 1;
    public IReadOnlyCollection<string> IncomeTaxCodes => ["FIT"];

    private const decimal Periods = 12m;

    private static readonly (decimal UpTo, decimal Rate)[] SingleBrackets =
        [(12400m, 0.10m), (50400m, 0.12m), (105700m, 0.22m), (201775m, 0.24m), (256225m, 0.32m), (640600m, 0.35m), (decimal.MaxValue, 0.37m)];

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        using var s = Parse(ctx.StatutoryJson);
        var lines = new List<StatutoryLine>();
        var wages = ctx.TaxableEarnings;
        if (wages <= 0) return lines;
        var ytd = ctx.YearToDateTaxableEarnings;

        var annual = Math.Max(0, wages * Periods - s.Decimal("standardDeduction", 16100m));
        var fit = Progressive(annual, s.Bands("federalBrackets", SingleBrackets)) / Periods;
        if (fit > 0) lines.Add(new("FIT", "Federal income tax", PayComponentType.Deduction, Money(fit), $"Annualised taxable {annual:N0}, single filer"));

        var ssBase = s.Decimal("socialSecurityWageBase", 184500m);
        var ssWages = Math.Max(0, Math.Min(wages, ssBase - ytd));
        if (ssWages > 0)
        {
            var ss = Money(ssWages * s.Decimal("socialSecurityRate", 0.062m));
            lines.Add(new("SS_EE", "Social Security (Employee)", PayComponentType.Deduction, ss));
            lines.Add(new("SS_ER", "Social Security (Employer)", PayComponentType.EmployerContribution, ss));
        }

        var medicare = Money(wages * s.Decimal("medicareRate", 0.0145m));
        var threshold = s.Decimal("additionalMedicareThreshold", 200000m);
        var additional = Math.Max(0, ytd + wages - Math.Max(threshold, ytd)) * s.Decimal("additionalMedicareRate", 0.009m);
        lines.Add(new("MEDICARE_EE", "Medicare (Employee)", PayComponentType.Deduction, Money(medicare + additional)));
        lines.Add(new("MEDICARE_ER", "Medicare (Employer)", PayComponentType.EmployerContribution, medicare));

        var futaWages = Math.Max(0, Math.Min(wages, s.Decimal("futaWageBase", 7000m) - ytd));
        if (futaWages > 0) lines.Add(new("FUTA_ER", "Federal unemployment (FUTA)", PayComponentType.EmployerContribution, Money(futaWages * s.Decimal("futaRate", 0.006m))));

        if (ctx.StateCode is not null && s.Map("stateTaxRates", []).TryGetValue(ctx.StateCode, out var stateRate) && stateRate > 0)
            lines.Add(new("SIT", $"State income tax ({ctx.StateCode.ToUpperInvariant()})", PayComponentType.Deduction, Money(wages * stateRate)));
        return lines;
    }

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var years = (ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1) / 365.25m;
        return new EndOfServiceResult(0, Math.Round(years, 4), "At-will employment: no statutory severance. Pay any contractual severance as a one-off earning.");
    }
}
