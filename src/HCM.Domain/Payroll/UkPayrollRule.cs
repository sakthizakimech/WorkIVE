using HCM.Domain.Employees;
using static HCM.Domain.Payroll.StatutorySettings;

namespace HCM.Domain.Payroll;

/// <summary>
/// United Kingdom (England, Wales and Northern Ireland rates), monthly payroll, 2026/27 defaults:
/// PAYE on the cumulative basis with the standard tax code (on the month 1 basis when there is no pay history in the tax year yet,
/// as for a starter without a P45) (personal allowance 12,570, tapered by 1 for every 2 above 100,000;
/// basic 20%, higher 40%, additional 45%); Class 1 National Insurance per pay period (employee 8% between the primary threshold and
/// the upper earnings limit, 2% above; employer 15% above the secondary threshold); workplace pension auto-enrolment on qualifying
/// earnings (employee 5%, employer 3%) for workers aged 22 to state pension age earning over the trigger.
/// End of service: statutory redundancy pay only, after 2 years — per completed year (up to 20, counting back from the leaving date)
/// half a week's pay under 22, one week from 22, one and a half weeks from 41, with weekly pay capped.
/// </summary>
public sealed class UkPayrollRule : IPayrollCountryRule
{
    public string CountryCode => "GB";
    public int? TaxYearStartMonth => 4;
    public IReadOnlyCollection<string> IncomeTaxCodes => ["PAYE"];

    private const decimal Periods = 12m;

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        using var s = Parse(ctx.StatutoryJson);
        var lines = new List<StatutoryLine>();
        var gross = ctx.Components.Where(c => c.Type == PayComponentType.Earning).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));

        // PAYE, cumulative: tax due on pay to date against allowance and bands to date, less tax already deducted.
        // With no pay history in the tax year, use the month 1 basis: one month's allowance and bands, nothing carried forward.
        var month1 = ctx.YearToDateTaxableEarnings == 0 && ctx.YearToDateTaxPaid == 0;
        var month = month1 ? 1 : Math.Clamp(ctx.PeriodMonthIndex, 1, 12);
        var payToDate = ctx.YearToDateTaxableEarnings + ctx.TaxableEarnings;
        var allowance = s.Decimal("personalAllowance", 12570m);
        var taper = s.Decimal("allowanceTaperThreshold", 100000m);
        var projected = payToDate / month * Periods;
        if (projected > taper) allowance = Math.Max(0, allowance - (projected - taper) / 2m);
        var fraction = month / Periods;
        var bands = s.Bands("taxBands", [(37700m, 0.20m), (125140m, 0.40m), (decimal.MaxValue, 0.45m)])
            .Select(b => (b.UpTo == decimal.MaxValue ? b.UpTo : b.UpTo * fraction, b.Rate)).ToArray();
        var taxableToDate = Math.Max(0, payToDate - allowance * fraction);
        var taxDue = Math.Floor(Progressive(taxableToDate, bands) * 100m) / 100m;
        var paye = Math.Max(0, taxDue - ctx.YearToDateTaxPaid);
        if (paye > 0) lines.Add(new("PAYE", "Income tax (PAYE)", PayComponentType.Deduction, Money(paye),
            month1 ? "Tax code 1257L M1 (no pay history in this tax year)" : $"Tax code 1257L, month {month}: pay to date {payToDate:N2}"));

        // Class 1 National Insurance on this period's earnings.
        var pt = s.Decimal("niPrimaryThreshold", 12570m) / Periods;
        var uel = s.Decimal("niUpperEarningsLimit", 50270m) / Periods;
        var st = s.Decimal("niSecondaryThreshold", 5000m) / Periods;
        var niEe = Math.Max(0, Math.Min(gross, uel) - pt) * s.Decimal("niMainRate", 0.08m) + Math.Max(0, gross - uel) * s.Decimal("niUpperRate", 0.02m);
        var niEr = Math.Max(0, gross - st) * s.Decimal("niEmployerRate", 0.15m);
        if (niEe > 0) lines.Add(new("NI_EE", "National Insurance (Employee)", PayComponentType.Deduction, Money(niEe)));
        if (niEr > 0) lines.Add(new("NI_ER", "National Insurance (Employer)", PayComponentType.EmployerContribution, Money(niEr)));

        // Workplace pension auto-enrolment on qualifying earnings.
        var age = ctx.Age ?? 30;
        if (age >= 22 && age < s.Decimal("statePensionAge", 66m) && gross * Periods >= s.Decimal("pensionTrigger", 10000m))
        {
            var qualifying = Math.Max(0, Math.Min(gross, s.Decimal("pensionUpperLimit", 50270m) / Periods) - s.Decimal("pensionLowerLimit", 6240m) / Periods);
            if (qualifying > 0)
            {
                lines.Add(new("PENSION_EE", "Workplace pension (Employee)", PayComponentType.Deduction, Money(qualifying * s.Decimal("pensionEmployeeRate", 0.05m))));
                lines.Add(new("PENSION_ER", "Workplace pension (Employer)", PayComponentType.EmployerContribution, Money(qualifying * s.Decimal("pensionEmployerRate", 0.03m))));
            }
        }
        return lines;
    }

    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext ctx)
    {
        var totalDays = ctx.LastWorkingDate.DayNumber - ctx.HireDate.DayNumber + 1;
        var exactYears = totalDays / 365.25m;
        if (ctx.TerminationType != TerminationType.Redundancy)
            return new EndOfServiceResult(0, Math.Round(exactYears, 4), "No statutory end-of-service payment unless the role is made redundant.");
        var completed = (int)Math.Floor(exactYears);
        if (completed < 2) return new EndOfServiceResult(0, Math.Round(exactYears, 4), "Statutory redundancy pay needs 2 years of continuous service.");

        using var s = Parse(ctx.StatutoryJson);
        var weekCap = s.Decimal("redundancyWeeklyPayCap", 719m);
        var weekly = Math.Min(ctx.LastGrossMonthly * 12m / 52m, weekCap);
        var years = Math.Min(completed, (int)s.Decimal("redundancyMaxYears", 20m));
        decimal weeks = 0;
        for (var i = 0; i < years; i++)
        {
            // Age during the i-th year counted back from the leaving date.
            var ageInYear = (ctx.Age ?? 30) - 1 - i;
            weeks += ageInYear >= 41 ? 1.5m : ageInYear >= 22 ? 1m : 0.5m;
        }
        return new EndOfServiceResult(Money(weeks * weekly), Math.Round(exactYears, 4),
            $"{weeks:0.#} weeks × weekly pay {weekly:N2} (cap {weekCap:N2}) for {years} completed year(s).");
    }
}
