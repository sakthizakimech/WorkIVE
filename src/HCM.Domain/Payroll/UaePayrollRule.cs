using HCM.Domain.Employees;

namespace HCM.Domain.Payroll;

/// <summary>
/// UAE: no personal income tax. GPSSA pension for UAE nationals on contribution salary, at the rates of the law they were registered under
/// (old or 2023 law) and the sector; other GCC nationals through the GCC extension.
/// Gratuity per Federal Decree-Law 33/2021: 21 days basic per year for the first 5 years, 30 days thereafter,
/// total capped at 2 years' wage; nothing under 1 year of continuous service. Unpaid leave days are excluded from service.
/// </summary>
public sealed class UaePayrollRule : IPayrollCountryRule
{
    public string CountryCode => "AE";

    // Federal Decree-Law 57/2023 applies to Emiratis first registered from 31 October 2023: employee 11%, employer 12.5% in the private
    // sector (15% in government; the state adds 2.5% for the private sector), contribution salary 3,000–70,000. Members registered earlier
    // keep Federal Law 7/1999 rates: employee 5%, employer 12.5% (15% in government), salary 1,000–50,000. Explicit rates in the settings
    // (employeePensionRate, employerPensionRate, pensionSalaryCap, pensionSalaryFloor) override both.
    private sealed record Rates(decimal Employee, decimal Employer, decimal Cap, decimal Floor, string Note);

    private static Rates RatesFor(PayrollCalculationContext ctx, StatutorySettings s)
    {
        var government = string.Equals(s.String("sector", "private"), "government", StringComparison.OrdinalIgnoreCase);
        var cutover = s.Date("newLawDate", new DateOnly(2023, 10, 31))!.Value;
        var newLaw = ctx.SchemeRegistrationDate >= cutover;
        var d = newLaw
            ? new Rates(0.11m, government ? 0.15m : 0.125m, 70000m, 3000m, "Decree-Law 57/2023")
            : new Rates(0.05m, government ? 0.15m : 0.125m, 50000m, 1000m, "Law 7/1999 (registered before 31 Oct 2023)");
        return new Rates(s.Decimal("employeePensionRate", d.Employee), s.Decimal("employerPensionRate", d.Employer), s.Decimal("pensionSalaryCap", d.Cap),
            s.Decimal("pensionSalaryFloor", d.Floor), d.Note + (government ? ", government sector" : ""));
    }

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        using var s = StatutorySettings.Parse(ctx.StatutoryJson);
        if (ctx.Nationality is null) return [];
        var contributionSalary = ctx.Components.Where(c => c.CountsForSocialSecurity)
            .Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));
        if (contributionSalary <= 0) return [];
        var rates = RatesFor(ctx, s);
        // Other GCC nationals stay in their home scheme (GCC extension), paid through GPSSA.
        if (!s.Strings("pensionNationalities", ["AE"]).Contains(ctx.Nationality, StringComparer.OrdinalIgnoreCase))
            return GccPensionExtension.Lines(CountryCode, ctx.Nationality, contributionSalary, rates.Cap, ctx.StatutoryJson);
        contributionSalary = Math.Clamp(contributionSalary, rates.Floor, rates.Cap);

        return
        [
            new StatutoryLine("GPSSA_EE", "Pension (Employee)", PayComponentType.Deduction, Math.Round(contributionSalary * rates.Employee, 2, MidpointRounding.AwayFromZero), rates.Note),
            new StatutoryLine("GPSSA_ER", "Pension (Employer)", PayComponentType.EmployerContribution, Math.Round(contributionSalary * rates.Employer, 2, MidpointRounding.AwayFromZero), rates.Note)
        ];
    }

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var serviceDays = ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1 - ctx.UnpaidLeaveDays;
        var years = Math.Max(0, serviceDays / 365m);
        if (years < 1) return new EndOfServiceResult(0, Math.Round(years, 4), "Less than one year of continuous service: no gratuity.");
        if (ctx.TerminationType == TerminationType.Absconding)
            return new EndOfServiceResult(0, Math.Round(years, 4), "Absconding: gratuity forfeited.");

        var dailyBasic = ctx.LastBasicMonthly * 12m / 365m;
        var firstFive = Math.Min(years, 5m);
        var beyond = Math.Max(0, years - 5m);
        var amount = dailyBasic * 21m * firstFive + dailyBasic * 30m * beyond;
        var cap = ctx.LastGrossMonthly * 24m;
        var capped = Math.Min(amount, cap);
        var breakdown = $"Daily basic {dailyBasic:N2} × (21 × {firstFive:N4} + 30 × {beyond:N4}) = {amount:N2}; cap 24 × wage = {cap:N2}.";
        return new EndOfServiceResult(Math.Round(capped, 2, MidpointRounding.AwayFromZero), Math.Round(years, 4), breakdown);
    }
}
