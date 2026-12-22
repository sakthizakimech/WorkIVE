using HCM.Domain.Employees;
using static HCM.Domain.Payroll.StatutorySettings;

namespace HCM.Domain.Payroll;

/// <summary>
/// Saudi Arabia: no personal income tax. GOSI on the contribution wage (components flagged for social security, normally basic + housing),
/// clamped to a floor and ceiling: Saudi nationals pay annuities and SANED (unemployment insurance) with a matching employer share, and the
/// employer pays occupational hazards for every employee. End-of-service award (Labour Law art. 84): half a month's wage for each of the
/// first five years and a full month for each year after; on resignation (art. 85) a third after 2 years, two thirds after 5, all after 10.
/// Annuity rates follow the employee's GOSI registration date: 9% before July 2024, rising to 11% by 2028 for those registered later.
/// </summary>
public sealed class SaudiPayrollRule : IPayrollCountryRule
{
    public string CountryCode => "SA";

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        using var s = Parse(ctx.StatutoryJson);
        var wage = ctx.Components.Where(c => c.CountsForSocialSecurity).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));
        if (wage <= 0) return [];
        wage = Math.Clamp(wage, s.Decimal("wageFloor", 1500m), s.Decimal("wageCeiling", 45000m));

        var lines = new List<StatutoryLine>();
        var nationals = s.Strings("gosiNationalities", ["SA"]);
        if (ctx.Nationality is not null && nationals.Contains(ctx.Nationality, StringComparer.OrdinalIgnoreCase))
        {
            var (annuity, tier) = AnnuityRate(ctx, s);
            lines.Add(new("GOSI_ANN_EE", "GOSI annuities (Employee)", PayComponentType.Deduction, Money(wage * s.Decimal("annuityEmployeeRate", annuity)), tier));
            lines.Add(new("GOSI_SANED_EE", "SANED (Employee)", PayComponentType.Deduction, Money(wage * s.Decimal("sanedEmployeeRate", 0.0075m))));
            lines.Add(new("GOSI_ANN_ER", "GOSI annuities (Employer)", PayComponentType.EmployerContribution, Money(wage * s.Decimal("annuityEmployerRate", annuity)), tier));
            lines.Add(new("GOSI_SANED_ER", "SANED (Employer)", PayComponentType.EmployerContribution, Money(wage * s.Decimal("sanedEmployerRate", 0.0075m))));
        }
        else lines.AddRange(GccPensionExtension.Lines(CountryCode, ctx.Nationality, wage, s.Decimal("wageCeiling", 45000m), ctx.StatutoryJson));
        lines.Add(new("GOSI_OH_ER", "GOSI occupational hazards (Employer)", PayComponentType.EmployerContribution, Money(wage * s.Decimal("hazardsEmployerRate", 0.02m))));
        return lines;
    }

    /// <summary>
    /// Annuity rate each side by registration: 9% for Saudis first registered before the new Social Insurance Law (3 July 2024); for those
    /// registered on or after it, 9% rising by 0.5 points every July from 2025 to 11% in July 2028. Fixed rates in the settings override this.
    /// </summary>
    private static (decimal Rate, string Note) AnnuityRate(PayrollCalculationContext ctx, StatutorySettings s)
    {
        var cutover = s.Date("newLawDate", new DateOnly(2024, 7, 3))!.Value;
        if (ctx.SchemeRegistrationDate < cutover) return (s.Decimal("annuityRateBeforeNewLaw", 0.09m), "Registered before July 2024");
        var steps = 0;
        for (var year = 2025; year <= 2028; year++) if (ctx.PeriodEnd >= new DateOnly(year, 7, 1)) steps++;
        var rate = s.Decimal("annuityRateNewLawStart", 0.09m) + steps * s.Decimal("annuityRateStep", 0.005m);
        return (Math.Min(rate, s.Decimal("annuityRateNewLawMax", 0.11m)), "Registered under the 2024 Social Insurance Law");
    }

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var days = ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1 - ctx.UnpaidLeaveDays;
        var years = Math.Max(0, days / 365m);
        if (ctx.TerminationType == TerminationType.Absconding)
            return new EndOfServiceResult(0, Math.Round(years, 4), "Absence without notice (art. 80): no end-of-service award.");

        var wage = ctx.LastBasicMonthly;
        var full = wage / 2m * Math.Min(years, 5m) + wage * Math.Max(0, years - 5m);
        var (share, reason) = ctx.TerminationType == TerminationType.Resignation
            ? years switch
            {
                < 2m => (0m, "resignation under 2 years: none"),
                < 5m => (1m / 3m, "resignation, 2–5 years: one third"),
                < 10m => (2m / 3m, "resignation, 5–10 years: two thirds"),
                _ => (1m, "resignation after 10 years: full award")
            }
            : (1m, "full award");
        var amount = Money(full * share);
        return new EndOfServiceResult(amount, Math.Round(years, 4),
            $"Wage {wage:N2} × (½ × {Math.Min(years, 5m):N4} + 1 × {Math.Max(0, years - 5m):N4}) = {full:N2}; {reason}.");
    }
}
