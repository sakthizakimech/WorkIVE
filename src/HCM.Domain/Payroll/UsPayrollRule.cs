using static HCM.Domain.Payroll.StatutorySettings;

namespace HCM.Domain.Payroll;

/// <summary>
/// United States, 2026 defaults, monthly payroll:
/// federal income tax withheld by annualising the period's taxable pay, deducting the standard deduction and applying the brackets for the
/// employee's W-4 filing status, with other income, extra deductions, the dependents credit and extra withholding; Social Security 6.2% each side up to the annual wage base; Medicare 1.45% each side plus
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
    private static readonly (decimal UpTo, decimal Rate)[] MarriedJointlyBrackets =
        [(24800m, 0.10m), (100800m, 0.12m), (211400m, 0.22m), (403550m, 0.24m), (512450m, 0.32m), (768700m, 0.35m), (decimal.MaxValue, 0.37m)];
    private static readonly (decimal UpTo, decimal Rate)[] HeadOfHouseholdBrackets =
        [(17700m, 0.10m), (67450m, 0.12m), (105700m, 0.22m), (201750m, 0.24m), (256200m, 0.32m), (640600m, 0.35m), (decimal.MaxValue, 0.37m)];

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        using var s = Parse(ctx.StatutoryJson);
        var lines = new List<StatutoryLine>();
        var wages = ctx.TaxableEarnings;
        if (wages <= 0) return lines;
        var ytd = ctx.YearToDateTaxableEarnings;

        // Federal income tax, annualised (IRS percentage method) with the employee's W-4: filing status, other income,
        // extra deductions, the dependents credit and extra withholding per period.
        var tax = ctx.TaxData;
        var (status, stdDefault, bracketKey, brackets) = tax.UsFilingStatus switch
        {
            UsFilingStatus.MarriedJointly => ("married filing jointly", 32200m, "federalBracketsMarriedJointly", MarriedJointlyBrackets),
            UsFilingStatus.HeadOfHousehold => ("head of household", 24150m, "federalBracketsHeadOfHousehold", HeadOfHouseholdBrackets),
            _ => ("single", 16100m, "federalBrackets", SingleBrackets)
        };
        var stdKey = tax.UsFilingStatus switch { UsFilingStatus.MarriedJointly => "standardDeductionMarriedJointly", UsFilingStatus.HeadOfHousehold => "standardDeductionHeadOfHousehold", _ => "standardDeduction" };
        var annual = Math.Max(0, wages * Periods + tax.UsOtherIncome - s.Decimal(stdKey, stdDefault) - tax.UsDeductions);
        var annualTax = Math.Max(0, Progressive(annual, s.Bands(bracketKey, brackets)) - tax.UsDependentsCredit);
        var fit = annualTax / Periods + tax.UsExtraWithholding;
        if (fit > 0) lines.Add(new("FIT", "Federal income tax", PayComponentType.Deduction, Money(fit), $"Annualised taxable {annual:N0}, {status}"));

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
