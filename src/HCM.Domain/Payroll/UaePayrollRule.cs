using System.Text.Json;
using HCM.Domain.Employees;

namespace HCM.Domain.Payroll;

/// <summary>
/// UAE: no personal income tax. GPSSA pension for UAE (and GCC) nationals on contribution salary.
/// Gratuity per Federal Decree-Law 33/2021: 21 days basic per year for the first 5 years, 30 days thereafter,
/// total capped at 2 years' wage; nothing under 1 year of continuous service. Unpaid leave days are excluded from service.
/// </summary>
public sealed class UaePayrollRule : IPayrollCountryRule
{
    public string CountryCode => "AE";

    private sealed record Settings(decimal EmployeePensionRate, decimal EmployerPensionRate, decimal PensionSalaryCap, decimal PensionSalaryFloor, string[] PensionNationalities)
    {
        public static Settings From(string json)
        {
            var defaults = new Settings(0.11m, 0.15m, 50000m, 3000m, ["AE"]);
            if (string.IsNullOrWhiteSpace(json)) return defaults;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            decimal Get(string name, decimal fallback) => root.TryGetProperty(name, out var v) && v.TryGetDecimal(out var d) ? d : fallback;
            var nats = root.TryGetProperty("pensionNationalities", out var n) && n.ValueKind == JsonValueKind.Array
                ? n.EnumerateArray().Select(x => x.GetString()!).ToArray() : defaults.PensionNationalities;
            return new Settings(Get("employeePensionRate", defaults.EmployeePensionRate), Get("employerPensionRate", defaults.EmployerPensionRate),
                Get("pensionSalaryCap", defaults.PensionSalaryCap), Get("pensionSalaryFloor", defaults.PensionSalaryFloor), nats);
        }
    }

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        var settings = Settings.From(ctx.StatutoryJson);
        if (ctx.Nationality is null) return [];
        var contributionSalary = ctx.Components.Where(c => c.CountsForSocialSecurity)
            .Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));
        if (contributionSalary <= 0) return [];
        // Other GCC nationals stay in their home scheme (GCC extension), paid through GPSSA.
        if (!settings.PensionNationalities.Contains(ctx.Nationality, StringComparer.OrdinalIgnoreCase))
            return GccPensionExtension.Lines(CountryCode, ctx.Nationality, contributionSalary, settings.PensionSalaryCap, ctx.StatutoryJson);
        contributionSalary = Math.Clamp(contributionSalary, settings.PensionSalaryFloor, settings.PensionSalaryCap);

        return
        [
            new StatutoryLine("GPSSA_EE", "Pension (Employee)", PayComponentType.Deduction, Math.Round(contributionSalary * settings.EmployeePensionRate, 2, MidpointRounding.AwayFromZero)),
            new StatutoryLine("GPSSA_ER", "Pension (Employer)", PayComponentType.EmployerContribution, Math.Round(contributionSalary * settings.EmployerPensionRate, 2, MidpointRounding.AwayFromZero))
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
