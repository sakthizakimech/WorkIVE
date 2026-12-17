using System.Text.Json;
using HCM.Domain.Employees;

namespace HCM.Domain.Payroll;

/// <summary>
/// India: EPF (12% employee / 12% employer on PF wages, wage ceiling configurable), ESI (0.75% / 3.25% when gross ≤ threshold),
/// Professional Tax (state slab), TDS under the new regime (default) or, when the employee's tax profile chooses it, the old regime with
/// their declared deductions and HRA exemption; standard deduction, 87A rebate and 4% cess, spread over remaining months.
/// Gratuity (Payment of Gratuity Act): 15/26 × last basic × completed years (≥ 5 years; rounded up when ≥ 6 months), capped.
/// </summary>
public sealed class IndiaPayrollRule : IPayrollCountryRule
{
    public string CountryCode => "IN";
    public int? TaxYearStartMonth => 4;
    public IReadOnlyCollection<string> IncomeTaxCodes => ["TDS"];

    public sealed record TaxSlab(decimal UpTo, decimal Rate);

    private sealed record Settings(
        decimal PfRate, decimal PfEmployerRate, decimal PfWageCeiling, bool PfOnFullWage,
        decimal EsiEmployeeRate, decimal EsiEmployerRate, decimal EsiThreshold,
        decimal StandardDeduction, decimal RebateLimit, decimal CessRate, TaxSlab[] Slabs,
        decimal GratuityCap, Dictionary<string, decimal> ProfessionalTaxByState, decimal ProfessionalTaxThreshold)
    {
        public static Settings From(string json)
        {
            var d = new Settings(0.12m, 0.12m, 15000m, false, 0.0075m, 0.0325m, 21000m, 75000m, 1200000m, 0.04m,
                [new(400000, 0), new(800000, 0.05m), new(1200000, 0.10m), new(1600000, 0.15m), new(2000000, 0.20m), new(2400000, 0.25m), new(decimal.MaxValue, 0.30m)],
                2000000m, new(StringComparer.OrdinalIgnoreCase) { ["KA"] = 200m, ["MH"] = 200m, ["TN"] = 208m, ["WB"] = 200m, ["TG"] = 200m, ["GJ"] = 200m }, 15000m);
            if (string.IsNullOrWhiteSpace(json)) return d;
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            decimal Get(string n, decimal f) => r.TryGetProperty(n, out var v) && v.TryGetDecimal(out var x) ? x : f;
            var slabs = r.TryGetProperty("taxSlabs", out var s) && s.ValueKind == JsonValueKind.Array
                ? s.EnumerateArray().Select(e => new TaxSlab(e.GetProperty("upTo").GetDecimal(), e.GetProperty("rate").GetDecimal())).ToArray()
                : d.Slabs;
            var pt = r.TryGetProperty("professionalTax", out var p) && p.ValueKind == JsonValueKind.Object
                ? p.EnumerateObject().ToDictionary(o => o.Name, o => o.Value.GetDecimal(), StringComparer.OrdinalIgnoreCase)
                : d.ProfessionalTaxByState;
            return new Settings(Get("pfRate", d.PfRate), Get("pfEmployerRate", d.PfEmployerRate), Get("pfWageCeiling", d.PfWageCeiling),
                r.TryGetProperty("pfOnFullWage", out var f) && f.ValueKind == JsonValueKind.True,
                Get("esiEmployeeRate", d.EsiEmployeeRate), Get("esiEmployerRate", d.EsiEmployerRate), Get("esiThreshold", d.EsiThreshold),
                Get("standardDeduction", d.StandardDeduction), Get("rebateLimit", d.RebateLimit), Get("cessRate", d.CessRate), slabs,
                Get("gratuityCap", d.GratuityCap), pt, Get("professionalTaxThreshold", d.ProfessionalTaxThreshold));
        }
    }

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        var s = Settings.From(ctx.StatutoryJson);
        var lines = new List<StatutoryLine>();
        var gross = ctx.Components.Where(c => c.Type == PayComponentType.Earning).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));

        // EPF on PF wages (components flagged for social security, typically BASIC + DA).
        var pfWage = ctx.Components.Where(c => c.CountsForSocialSecurity).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));
        if (pfWage > 0)
        {
            var wage = s.PfOnFullWage ? pfWage : Math.Min(pfWage, s.PfWageCeiling);
            lines.Add(new("PF_EE", "Provident Fund (Employee)", PayComponentType.Deduction, Round(wage * s.PfRate)));
            lines.Add(new("PF_ER", "Provident Fund (Employer)", PayComponentType.EmployerContribution, Round(wage * s.PfEmployerRate)));
        }

        // ESI when gross within threshold.
        if (gross > 0 && gross <= s.EsiThreshold)
        {
            lines.Add(new("ESI_EE", "ESI (Employee)", PayComponentType.Deduction, Math.Ceiling(gross * s.EsiEmployeeRate)));
            lines.Add(new("ESI_ER", "ESI (Employer)", PayComponentType.EmployerContribution, Math.Ceiling(gross * s.EsiEmployerRate)));
        }

        // Professional tax by state.
        if (ctx.StateCode is not null && s.ProfessionalTaxByState.TryGetValue(ctx.StateCode, out var pt) && gross > s.ProfessionalTaxThreshold)
            lines.Add(new("PT", "Professional Tax", PayComponentType.Deduction, pt));

        // TDS: project annual taxable income, compute annual tax, deduct remaining tax evenly across remaining months of FY.
        var monthsRemaining = Math.Max(1, 12 - ctx.PeriodMonthIndex + 1);
        var projectedAnnual = ctx.YearToDateTaxableEarnings + ctx.TaxableEarnings * monthsRemaining;
        var tax = ctx.TaxData;
        decimal annualTax;
        string basis;
        if (tax.IndiaRegime == IndiaTaxRegime.Old)
        {
            var monthlyBasic = ctx.ComponentAmounts.GetValueOrDefault(Json(ctx.StatutoryJson, "basicComponent", "BASIC"));
            var monthlyHra = ctx.ComponentAmounts.GetValueOrDefault(Json(ctx.StatutoryJson, "hraComponent", "HRA"));
            var (deductions, detail) = OldRegimeDeductions(tax.IndiaDeclarations, monthlyBasic * 12m, monthlyHra * 12m);
            annualTax = OldRegimeTax(projectedAnnual, deductions, ctx.StatutoryJson);
            basis = $"old regime, deductions {deductions:N0} ({detail})";
        }
        else
        {
            annualTax = AnnualTax(projectedAnnual, s);
            basis = "new regime";
        }
        var remainingTax = Math.Max(0, annualTax - ctx.YearToDateTaxPaid);
        var monthlyTds = Math.Round(remainingTax / monthsRemaining, 0, MidpointRounding.AwayFromZero);
        if (monthlyTds > 0) lines.Add(new("TDS", "Income Tax (TDS)", PayComponentType.Deduction, monthlyTds, $"Projected annual taxable {projectedAnnual:N0}; annual tax {annualTax:N0}; {basis}"));

        return lines;
    }

    public static decimal AnnualTax(decimal annualGross, IReadOnlyList<TaxSlab> slabs, decimal standardDeduction, decimal rebateLimit, decimal cessRate)
    {
        var taxable = Math.Max(0, annualGross - standardDeduction);
        decimal tax = 0, lower = 0;
        foreach (var slab in slabs)
        {
            if (taxable <= lower) break;
            var upper = Math.Min(taxable, slab.UpTo);
            tax += (upper - lower) * slab.Rate;
            lower = slab.UpTo;
        }
        if (taxable <= rebateLimit) tax = 0;
        else
        {
            // Marginal relief: tax payable cannot exceed income above the rebate limit.
            tax = Math.Min(tax, taxable - rebateLimit);
        }
        return Math.Round(tax * (1 + cessRate), 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Chapter VI-A and house-property deductions under the old regime, each within its cap, plus the HRA exemption:
    /// the least of HRA received, rent paid less 10% of basic, and 50% (metro) or 40% of basic.
    /// </summary>
    public static (decimal Total, string Detail) OldRegimeDeductions(IReadOnlyDictionary<string, decimal> declared, decimal annualBasic, decimal annualHra)
    {
        decimal Capped(string section) => IndiaDeclarationSections.Caps.TryGetValue(section, out var cap)
            ? Math.Min(declared.GetValueOrDefault(section), cap) : declared.GetValueOrDefault(section);
        var parts = new List<(string Name, decimal Amount)>
        {
            ("80C", Capped(IndiaDeclarationSections.Section80C)), ("80CCD(1B)", Capped(IndiaDeclarationSections.Section80CCD1B)),
            ("80D", Capped(IndiaDeclarationSections.Section80D)), ("80E", Capped(IndiaDeclarationSections.Section80E)),
            ("80G", Capped(IndiaDeclarationSections.Section80G)), ("24(b)", Capped(IndiaDeclarationSections.HomeLoanInterest))
        };
        var rent = declared.GetValueOrDefault(IndiaDeclarationSections.RentPaid);
        if (rent > 0 && annualHra > 0)
        {
            var metro = declared.GetValueOrDefault(IndiaDeclarationSections.MetroCity) > 0;
            var hra = Math.Max(0, Math.Min(annualHra, Math.Min(rent - annualBasic * 0.10m, annualBasic * (metro ? 0.50m : 0.40m))));
            parts.Add(("HRA", hra));
        }
        var used = parts.Where(p => p.Amount > 0).ToList();
        return (used.Sum(p => p.Amount), used.Count == 0 ? "none declared" : string.Join(", ", used.Select(p => $"{p.Name} {p.Amount:N0}")));
    }

    /// <summary>Old regime: standard deduction 50,000, slabs 0 / 5% / 20% / 30%, section 87A rebate of up to 12,500 when taxable income is at most 5 lakh, 4% cess.</summary>
    public static decimal OldRegimeTax(decimal annualGross, decimal deductions, string statutoryJson = "{}")
    {
        using var s = StatutorySettings.Parse(statutoryJson);
        var taxable = Math.Max(0, annualGross - s.Decimal("oldRegimeStandardDeduction", 50000m) - deductions);
        var tax = StatutorySettings.Progressive(taxable, s.Bands("oldRegimeSlabs", [(250000m, 0m), (500000m, 0.05m), (1000000m, 0.20m), (decimal.MaxValue, 0.30m)]));
        if (taxable <= s.Decimal("oldRegimeRebateLimit", 500000m)) tax = Math.Max(0, tax - s.Decimal("oldRegimeRebate", 12500m));
        return Math.Round(tax * (1 + s.Decimal("cessRate", 0.04m)), 0, MidpointRounding.AwayFromZero);
    }

    private static string Json(string json, string name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
    }

    /// <summary>New-regime annual tax (with standard deduction, rebate, marginal relief and cess) under the country's statutory settings.</summary>
    public static decimal NewRegimeTax(decimal annualGross, string statutoryJson = "{}") => AnnualTax(annualGross, Settings.From(statutoryJson));

    public static decimal NewRegimeStandardDeduction(string statutoryJson = "{}") => Settings.From(statutoryJson).StandardDeduction;

    public static decimal OldRegimeStandardDeduction(string statutoryJson = "{}")
    {
        using var s = StatutorySettings.Parse(statutoryJson);
        return s.Decimal("oldRegimeStandardDeduction", 50000m);
    }

    private static decimal AnnualTax(decimal annualGross, Settings s) => AnnualTax(annualGross, s.Slabs, s.StandardDeduction, s.RebateLimit, s.CessRate);

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var s = Settings.From(ctx.StatutoryJson);
        var totalDays = ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1;
        var exactYears = totalDays / 365m;
        var completedYears = Math.Floor(exactYears);
        var fraction = exactYears - completedYears;
        if (fraction >= 0.5m) completedYears += 1; // > 6 months counts as a full year
        var eligible = exactYears >= 5m || ctx.TerminationType is TerminationType.Death || (ctx.TerminationType is TerminationType.Retirement && exactYears >= 4.8m);
        if (!eligible) return new EndOfServiceResult(0, Math.Round(exactYears, 4), "Gratuity requires 5 years of continuous service.");
        var amount = ctx.LastBasicMonthly * 15m / 26m * completedYears;
        var capped = Math.Min(amount, s.GratuityCap);
        return new EndOfServiceResult(Math.Round(capped, 0, MidpointRounding.AwayFromZero), Math.Round(exactYears, 4),
            $"15/26 × {ctx.LastBasicMonthly:N2} × {completedYears} years = {amount:N2}; cap {s.GratuityCap:N0}.");
    }

    private static decimal Round(decimal v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);
}
