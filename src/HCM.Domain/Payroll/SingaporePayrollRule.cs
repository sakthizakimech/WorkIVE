using static HCM.Domain.Payroll.StatutorySettings;

namespace HCM.Domain.Payroll;

/// <summary>
/// Singapore, 2026 defaults. Income tax is assessed on the individual each year, so nothing is withheld.
/// CPF for citizens (and any other nationality listed in <c>cpfNationalities</c>, e.g. permanent residents) by age band; ordinary wages
/// (recurring pay) are capped at the monthly ceiling, additional wages (bonuses and other one-off pay) are added in full; no CPF up to 50,
/// employer only up to 500, the employee share phased in up to 750. Total rounded to the dollar, employee share rounded down.
/// Skills Development Levy for every employee: 0.25% of gross, between 2 and 11.25.
/// No statutory end-of-service benefit: retrenchment benefits follow the employment contract.
/// </summary>
public sealed class SingaporePayrollRule : IPayrollCountryRule
{
    public string CountryCode => "SG";
    public int? TaxYearStartMonth => 1;

    private static readonly (decimal UpTo, decimal Rate)[] EmployeeRates = [(55, 0.20m), (60, 0.18m), (65, 0.125m), (70, 0.075m), (decimal.MaxValue, 0.05m)];
    private static readonly (decimal UpTo, decimal Rate)[] EmployerRates = [(55, 0.17m), (60, 0.16m), (65, 0.125m), (70, 0.09m), (decimal.MaxValue, 0.075m)];

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        using var s = Parse(ctx.StatutoryJson);
        var lines = new List<StatutoryLine>();
        var earnings = ctx.Components.Where(c => c.Type == PayComponentType.Earning).ToList();
        var gross = earnings.Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));

        var nationals = s.Strings("cpfNationalities", ["SG"]);
        if (ctx.Nationality is not null && nationals.Contains(ctx.Nationality, StringComparer.OrdinalIgnoreCase) && gross > 50)
        {
            var ordinary = Math.Min(earnings.Where(c => c.IsRecurring).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code)), s.Decimal("ordinaryWageCeiling", 8000m));
            var additional = earnings.Where(c => !c.IsRecurring).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));
            var wages = ordinary + additional;
            var age = ctx.Age ?? 30;
            var eeRate = RateFor(s.Bands("employeeRates", EmployeeRates), age);
            var erRate = RateFor(s.Bands("employerRates", EmployerRates), age);

            var employer = wages * erRate;
            var employee = wages <= 500 ? 0m : wages <= 750 ? eeRate / 0.20m * 0.6m * (wages - 500) : wages * eeRate;
            var total = Math.Round(employer + employee, 0, MidpointRounding.AwayFromZero);
            var employeeShare = Math.Floor(employee);
            if (employeeShare > 0) lines.Add(new("CPF_EE", "CPF (Employee)", PayComponentType.Deduction, employeeShare, $"Age {age}: {eeRate:P1} of {wages:N2}"));
            lines.Add(new("CPF_ER", "CPF (Employer)", PayComponentType.EmployerContribution, total - employeeShare, $"Age {age}: {erRate:P1} of {wages:N2}"));
        }

        if (gross > 0)
        {
            var sdl = Math.Clamp(gross * s.Decimal("sdlRate", 0.0025m), s.Decimal("sdlMinimum", 2m), s.Decimal("sdlMaximum", 11.25m));
            lines.Add(new("SDL_ER", "Skills Development Levy (Employer)", PayComponentType.EmployerContribution, Money(sdl)));
        }
        return lines;
    }

    private static decimal RateFor((decimal UpTo, decimal Rate)[] bands, int age) => bands.First(b => age <= b.UpTo).Rate;

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var years = (ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1) / 365m;
        return new EndOfServiceResult(0, Math.Round(years, 4), "No statutory end-of-service benefit in Singapore; retrenchment benefits follow the employment contract.");
    }
}
