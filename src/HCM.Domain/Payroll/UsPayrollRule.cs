using static HCM.Domain.Payroll.StatutorySettings;

namespace HCM.Domain.Payroll;

/// <summary>
/// United States, 2026 defaults, monthly payroll:
/// federal income tax withheld by annualising the period's taxable pay, deducting the standard deduction and applying the brackets for the
/// employee's W-4 filing status, with other income, extra deductions, the dependents credit and extra withholding; Social Security 6.2% each side up to the annual wage base; Medicare 1.45% each side plus
/// 0.9% additional employee Medicare on wages above 200,000 in the year; FUTA 0.6% on the first 7,000 (after the full state credit).
/// State income tax by the employee's state (brackets for CA and NY, flat rates elsewhere, none in no-income-tax states), state
/// unemployment insurance (SUTA) up to each state's wage base, and California SDI; all overridable in the statutory settings.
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

        if (ctx.StateCode is { } state)
        {
            var st = state.Trim().ToUpperInvariant();
            // State income tax: a flat rate set in stateTaxRates wins; otherwise the state's brackets on annualised wages, else its flat rate.
            decimal sit = 0;
            string basis = "";
            if (s.Map("stateTaxRates", []).TryGetValue(st, out var flat)) { sit = wages * flat; basis = $"{flat:P2} flat"; }
            else if (s.BandMap("stateTaxBrackets", StateBrackets).TryGetValue(st, out var bands) && bands.Length > 0)
            {
                sit = Progressive(wages * Periods, bands) / Periods;
                basis = $"state brackets on annualised {wages * Periods:N0}";
            }
            else if (StateFlatRates.TryGetValue(st, out var rate)) { sit = wages * rate; basis = $"{rate:P2} flat"; }
            if (sit > 0) lines.Add(new("SIT", $"State income tax ({st})", PayComponentType.Deduction, Money(sit), basis));

            // State unemployment insurance (employer): the employer's assigned rate on wages up to the state's wage base.
            if (s.Table("suta", DefaultSuta).TryGetValue(st, out var suta))
            {
                var baseCap = suta.GetValueOrDefault("wageBase", [0]).FirstOrDefault();
                var sutaRate = suta.GetValueOrDefault("rate", [0]).FirstOrDefault();
                var sutaWages = Math.Max(0, Math.Min(wages, baseCap - ytd));
                if (sutaWages > 0 && sutaRate > 0)
                    lines.Add(new("SUTA_ER", $"State unemployment ({st})", PayComponentType.EmployerContribution, Money(sutaWages * sutaRate), $"{sutaRate:P2} up to {baseCap:N0}"));
            }

            // California State Disability Insurance (employee, no wage ceiling).
            if (st == "CA")
            {
                var sdi = Money(wages * s.Decimal("caSdiRate", 0.013m));
                if (sdi > 0) lines.Add(new("CA_SDI", "State Disability Insurance (CA)", PayComponentType.Deduction, sdi));
            }
        }
        return lines;
    }

    public IReadOnlyList<string> Warnings(PayrollCalculationContext ctx)
    {
        if (ctx.TaxableEarnings <= 0) return [];
        if (string.IsNullOrWhiteSpace(ctx.StateCode)) return ["No state in the home address: state income tax and unemployment insurance were not calculated."];
        using var s = Parse(ctx.StatutoryJson);
        var st = ctx.StateCode.Trim().ToUpperInvariant();
        var warnings = new List<string>();
        if (!s.Map("stateTaxRates", []).ContainsKey(st) && !s.BandMap("stateTaxBrackets", StateBrackets).ContainsKey(st) && !StateFlatRates.ContainsKey(st))
            warnings.Add($"No income tax rate is set up for state {st}: nothing was withheld. Add it under Statutory rules (stateTaxRates).");
        if (!s.Table("suta", DefaultSuta).ContainsKey(st)) warnings.Add($"No unemployment insurance rate is set up for state {st}. Add it under Statutory rules (suta).");
        return warnings;
    }

    // Indicative single-filer tables; override per state with "stateTaxBrackets", "stateTaxRates" and "suta".
    private static readonly Dictionary<string, (decimal UpTo, decimal Rate)[]> StateBrackets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CA"] = [(11079m, 0.01m), (26264m, 0.02m), (41452m, 0.04m), (57542m, 0.06m), (72724m, 0.08m), (371479m, 0.093m), (445771m, 0.103m), (742953m, 0.113m), (1000000m, 0.123m), (decimal.MaxValue, 0.133m)],
        ["NY"] = [(8500m, 0.04m), (11700m, 0.045m), (13900m, 0.0525m), (80650m, 0.055m), (215400m, 0.06m), (1077550m, 0.0685m), (5000000m, 0.0965m), (25000000m, 0.103m), (decimal.MaxValue, 0.109m)]
    };

    private static readonly Dictionary<string, decimal> StateFlatRates = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AK"] = 0, ["FL"] = 0, ["NV"] = 0, ["NH"] = 0, ["SD"] = 0, ["TN"] = 0, ["TX"] = 0, ["WA"] = 0, ["WY"] = 0,
        ["AZ"] = 0.025m, ["CO"] = 0.044m, ["GA"] = 0.0519m, ["IA"] = 0.038m, ["ID"] = 0.053m, ["IL"] = 0.0495m, ["IN"] = 0.03m, ["KY"] = 0.035m,
        ["LA"] = 0.03m, ["MA"] = 0.05m, ["MI"] = 0.0425m, ["MS"] = 0.044m, ["NC"] = 0.0399m, ["PA"] = 0.0307m, ["UT"] = 0.045m
    };

    private static readonly Dictionary<string, Dictionary<string, decimal[]>> DefaultSuta = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CA"] = Suta(7000m, 0.034m), ["NY"] = Suta(12800m, 0.041m), ["TX"] = Suta(9000m, 0.027m), ["FL"] = Suta(7000m, 0.027m),
        ["IL"] = Suta(13916m, 0.0395m), ["NJ"] = Suta(43300m, 0.028m), ["MA"] = Suta(15000m, 0.0242m), ["WA"] = Suta(72800m, 0.0122m)
    };

    private static Dictionary<string, decimal[]> Suta(decimal wageBase, decimal rate) => new(StringComparer.OrdinalIgnoreCase) { ["wageBase"] = [wageBase], ["rate"] = [rate] };

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var years = (ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1) / 365.25m;
        return new EndOfServiceResult(0, Math.Round(years, 4), "At-will employment: no statutory severance. Pay any contractual severance as a one-off earning.");
    }
}
