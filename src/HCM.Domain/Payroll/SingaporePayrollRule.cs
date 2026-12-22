using static HCM.Domain.Payroll.StatutorySettings;

namespace HCM.Domain.Payroll;

/// <summary>
/// Singapore, 2026 defaults. Income tax is assessed on the individual each year, so nothing is withheld.
/// CPF for citizens (and any other nationality listed in <c>cpfNationalities</c>, e.g. permanent residents) by age band; ordinary wages
/// (recurring pay) are capped at the monthly ceiling, additional wages (bonuses and other one-off pay) at 102,000 a year less the year's
/// ordinary wages (this month's wages are assumed for the rest of the year); permanent residents pay the full rates; no CPF up to 50,
/// employer only up to 500, the employee share phased in up to 750. Total rounded to the dollar, employee share rounded down.
/// Skills Development Levy for every employee: 0.25% of gross, between 2 and 11.25. Self-Help Group fund deduction chosen by the employee,
/// and the foreign worker levy for S Pass and Work Permit holders.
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
        var pass = ctx.StatutoryProfile.SgPassType;
        // A work-pass holder is not a citizen or permanent resident, whatever nationality list is configured.
        var contributes = pass == SgPassType.PermanentResident
            || (pass == SgPassType.None && ctx.Nationality is not null && nationals.Contains(ctx.Nationality, StringComparer.OrdinalIgnoreCase));
        if (contributes && gross > 50)
        {
            var ceiling = s.Decimal("ordinaryWageCeiling", 8000m);
            decimal Ordinary(IReadOnlyDictionary<string, decimal> pay) => Math.Min(earnings.Where(c => c.IsRecurring).Sum(c => pay.GetValueOrDefault(c.Code)), ceiling);
            var ordinary = Ordinary(ctx.ComponentAmounts);
            var additional = earnings.Where(c => !c.IsRecurring).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));
            if (additional > 0)
            {
                var monthsLeft = Math.Max(1, 13 - ctx.PeriodMonthIndex);
                var yearOrdinary = ctx.YearToDatePayslips.Sum(Ordinary) + ordinary * monthsLeft;
                var room = Math.Max(0, s.Decimal("annualWageCeiling", 102000m) - yearOrdinary);
                var earlier = ctx.YearToDatePayslips.Sum(p => earnings.Where(c => !c.IsRecurring).Sum(c => p.GetValueOrDefault(c.Code)));
                additional = Math.Min(additional, Math.Max(0, room - earlier));
            }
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

        // Self-Help Group fund chosen by the employee (CDAC, MBMF, SINDA, ECF): a flat monthly amount by total wages.
        var fund = ctx.StatutoryProfile.SgShgFund;
        if (fund != SgShgFund.None && gross > 0)
        {
            var (key, name, bands) = fund switch
            {
                SgShgFund.Cdac => ("cdacBands", "CDAC", Cdac),
                SgShgFund.Mbmf => ("mbmfBands", "MBMF", Mbmf),
                SgShgFund.Sinda => ("sindaBands", "SINDA", Sinda),
                _ => ("ecfBands", "ECF", Ecf)
            };
            var amount = BandValue(gross, s.Bands(key, bands));
            if (amount > 0) lines.Add(new($"SHG_{name}", $"{name} fund", PayComponentType.Deduction, amount, $"Total wages {gross:N2}"));
        }

        // Foreign worker levy for S Pass and Work Permit holders (monthly, employer only; the tier and sector rates vary).
        var levy = ctx.StatutoryProfile.SgPassType switch
        {
            SgPassType.SPass => s.Decimal("levySPass", 650m),
            SgPassType.WorkPermit => s.Decimal("levyWorkPermit", 300m),
            _ => 0m
        };
        if (levy > 0) lines.Add(new("FWL_ER", "Foreign worker levy (Employer)", PayComponentType.EmployerContribution, levy, ctx.StatutoryProfile.SgPassType == SgPassType.SPass ? "S Pass" : "Work Permit"));

        if (gross > 0)
        {
            var sdl = Math.Clamp(gross * s.Decimal("sdlRate", 0.0025m), s.Decimal("sdlMinimum", 2m), s.Decimal("sdlMaximum", 11.25m));
            lines.Add(new("SDL_ER", "Skills Development Levy (Employer)", PayComponentType.EmployerContribution, Money(sdl)));
        }
        return lines;
    }

    // Monthly contributions by total wages (upper bound of each band, amount); override with cdacBands, mbmfBands, sindaBands, ecfBands
    // as [{ "upTo": 2000, "amount": 0.5 }, …].
    private static readonly (decimal, decimal)[] Cdac = [(2000m, 0.50m), (3500m, 1.00m), (5000m, 1.50m), (7500m, 2.00m), (decimal.MaxValue, 3.00m)];
    private static readonly (decimal, decimal)[] Mbmf = [(1000m, 3.00m), (2000m, 4.50m), (3000m, 6.50m), (4000m, 15.00m), (6000m, 19.50m), (8000m, 22.00m), (10000m, 24.00m), (decimal.MaxValue, 26.00m)];
    private static readonly (decimal, decimal)[] Sinda = [(1000m, 1.00m), (1500m, 3.00m), (2500m, 5.00m), (4500m, 7.00m), (7500m, 9.00m), (10000m, 12.00m), (15000m, 18.00m), (decimal.MaxValue, 30.00m)];
    private static readonly (decimal, decimal)[] Ecf = [(1000m, 2.00m), (1500m, 4.00m), (2500m, 6.00m), (4000m, 9.00m), (7000m, 12.00m), (10000m, 16.00m), (decimal.MaxValue, 20.00m)];

    private static decimal RateFor((decimal UpTo, decimal Rate)[] bands, int age) => bands.First(b => age <= b.UpTo).Rate;

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var years = (ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1) / 365m;
        return new EndOfServiceResult(0, Math.Round(years, 4), "No statutory end-of-service benefit in Singapore; retrenchment benefits follow the employment contract.");
    }
}
