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
/// Statutory sick, maternity and paternity pay for unpaid absence of the matching leave types.
/// End of service: statutory redundancy pay only, after 2 years — per completed year (up to 20, counting back from the leaving date)
/// half a week's pay under 22, one week from 22, one and a half weeks from 41, with weekly pay capped.
/// </summary>
public sealed class UkPayrollRule : IPayrollCountryRule
{
    public string CountryCode => "GB";
    public int? TaxYearStartMonth => 4;
    public IReadOnlyCollection<string> IncomeTaxCodes => ["PAYE"];

    private const decimal Periods = 12m;

    /// <summary>
    /// Scottish bands for 2025/26 on income above the personal allowance: starter 19%, basic 20%, intermediate 21%, higher 42%,
    /// advanced 45% (to 125,140) and top 48%. Override with the statutory key <c>scottishTaxBands</c> as rates change.
    /// </summary>
    private static readonly (decimal, decimal)[] ScottishBands =
        [(2827m, 0.19m), (14921m, 0.20m), (31092m, 0.21m), (62430m, 0.42m), (125140m, 0.45m), (decimal.MaxValue, 0.48m)];

    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext ctx)
    {
        using var s = Parse(ctx.StatutoryJson);
        var lines = new List<StatutoryLine>();
        var gross = ctx.Components.Where(c => c.Type == PayComponentType.Earning).Sum(c => ctx.ComponentAmounts.GetValueOrDefault(c.Code));

        // Statutory sick, maternity and paternity pay for unpaid absence (company sick or maternity pay, when paid, already covers them).
        // They are taxable and count for National Insurance.
        var statutoryPay = StatutoryPay(ctx, s);
        lines.AddRange(statutoryPay);
        var extra = statutoryPay.Sum(l => l.Amount);
        gross += extra;
        ctx = ctx with { TaxableEarnings = ctx.TaxableEarnings + extra };

        // PAYE. The employee's tax code (tax profile) or, without one, 1257L with the allowance tapered above 100,000.
        // Cumulative: tax due on pay to date against allowance and bands to date, less tax already deducted. With no pay history in the
        // tax year, or a W1/M1 code, use the month 1 basis: one month's allowance and bands, nothing carried forward.
        var code = UkTaxCodes.Parse(ctx.TaxData.UkTaxCode, s.Decimal("higherRate", 0.40m), s.Decimal("additionalRate", 0.45m), s.Decimal("basicRate", 0.20m),
            s.Map("scottishFlatRates", new Dictionary<string, decimal>(UkTaxCodes.ScottishFlatRates)));
        var codeLabel = code?.Code ?? "1257L";
        var month1 = code?.NonCumulative == true || (ctx.YearToDateTaxableEarnings == 0 && ctx.YearToDateTaxPaid == 0);
        var month = month1 ? 1 : Math.Clamp(ctx.PeriodMonthIndex, 1, 12);
        var payToDate = (month1 ? 0 : ctx.YearToDateTaxableEarnings) + ctx.TaxableEarnings;
        var paidToDate = month1 ? 0 : ctx.YearToDateTaxPaid;
        var fraction = month / Periods;
        decimal taxDue;
        if (code?.NoTax == true) taxDue = 0;
        else if (code?.FlatRate is { } flat) taxDue = Math.Floor(payToDate * flat * 100m) / 100m;
        else
        {
            var allowance = code?.Allowance ?? s.Decimal("personalAllowance", 12570m);
            if (code is null)
            {
                var projected = payToDate / month * Periods;
                var taper = s.Decimal("allowanceTaperThreshold", 100000m);
                if (projected > taper) allowance = Math.Max(0, allowance - (projected - taper) / 2m);
            }
            // Scottish taxpayers (S codes) have their own bands; Welsh (C codes) follow the rest of the UK unless set otherwise.
            (decimal, decimal)[] ruk = [(37700m, 0.20m), (125140m, 0.40m), (decimal.MaxValue, 0.45m)];
            var bands = (code?.Scottish == true ? s.Bands("scottishTaxBands", ScottishBands)
                    : code?.Welsh == true ? s.Bands("welshTaxBands", s.Bands("taxBands", ruk))
                    : s.Bands("taxBands", ruk))
                .Select(b => (b.UpTo == decimal.MaxValue ? b.UpTo : b.UpTo * fraction, b.Rate)).ToArray();
            var taxableToDate = Math.Max(0, payToDate - allowance * fraction);
            taxDue = Math.Floor(Progressive(taxableToDate, bands) * 100m) / 100m;
        }
        var paye = Math.Max(0, taxDue - paidToDate);
        // K codes: the overriding limit stops tax taking more than half of the period's pay.
        if (code is { Allowance: < 0 }) paye = Math.Min(paye, Math.Floor(ctx.TaxableEarnings * s.Decimal("overridingLimit", 0.5m) * 100m) / 100m);
        if (paye > 0)
        {
            var note = month1 ? $"Tax code {codeLabel}, month 1 basis" : $"Tax code {codeLabel}, month {month}: pay to date {payToDate:N2}";
            if (code?.Scottish == true) note += "; Scottish rates";
            else if (code?.Welsh == true) note += "; Welsh rates";
            lines.Add(new("PAYE", "Income tax (PAYE)", PayComponentType.Deduction, Money(paye), note));
        }

        // Student and postgraduate loans: a share of the period's pay above each plan's threshold, rounded down to whole pounds.
        foreach (var plan in ctx.TaxData.UkStudentLoanPlans)
        {
            var (key, threshold, rate) = plan switch
            {
                "1" => ("plan1", 26900m, 0.09m), "2" => ("plan2", 29385m, 0.09m), "4" => ("plan4", 33795m, 0.09m),
                "5" => ("plan5", 25000m, 0.09m), "PG" => ("postgraduate", 21000m, 0.06m), _ => ("", 0m, 0m)
            };
            if (rate == 0) continue;
            var repay = Math.Floor(Math.Max(0, gross - s.Decimal($"studentLoan.{key}Threshold", threshold) / Periods) * s.Decimal($"studentLoan.{key}Rate", rate));
            if (repay > 0) lines.Add(new(plan == "PG" ? "PGL" : "SL", plan == "PG" ? "Postgraduate loan" : $"Student loan (plan {plan})", PayComponentType.Deduction, repay));
        }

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

    /// <summary>
    /// SSP from the first qualifying day (2026 rules: no waiting days, no lower earnings limit) at the lower of the weekly rate and 80% of
    /// average weekly earnings, per qualifying day (Monday to Friday). SMP: 90% of average weekly earnings for 6 weeks, then the lower of
    /// the weekly rate and 90% for 33 weeks. SPP: the lower of the weekly rate and 90% for up to 2 weeks. Average weekly earnings are
    /// taken from the contractual monthly pay. Leave types are recognised by code (sspLeaveCodes, smpLeaveCodes, sppLeaveCodes).
    /// </summary>
    private static List<StatutoryLine> StatutoryPay(PayrollCalculationContext ctx, StatutorySettings s)
    {
        var result = new List<StatutoryLine>();
        var unpaid = ctx.AbsenceSpans.Where(a => !a.IsPaid).ToList();
        if (unpaid.Count == 0) return result;
        var awe = (ctx.ContractualMonthlyGross ?? ctx.TaxableEarnings) * 12m / 52m;
        var ssp = s.Strings("sspLeaveCodes", ["SICK", "SL", "SICK_UNPAID", "SSP"]);
        var smp = s.Strings("smpLeaveCodes", ["MATERNITY", "MAT", "ML", "SMP"]);
        var spp = s.Strings("sppLeaveCodes", ["PATERNITY", "PAT", "PL", "SPP"]);
        var waiting = (int)s.Decimal("sspWaitingDays", 0m);

        decimal sspDays = 0, smpAmount = 0, sppAmount = 0;
        foreach (var a in unpaid)
        {
            var from = a.Start > ctx.PeriodStart ? a.Start : ctx.PeriodStart;
            var to = a.End < ctx.PeriodEnd ? a.End : ctx.PeriodEnd;
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var dayIndex = d.DayNumber - a.Start.DayNumber;
                var week = dayIndex / 7;
                if (ssp.Contains(a.LeaveCode, StringComparer.OrdinalIgnoreCase))
                {
                    if (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
                    var qualifyingBefore = CountWeekdays(a.Start, d.AddDays(-1));
                    if (qualifyingBefore >= waiting && qualifyingBefore < 28 * 5) sspDays++;
                }
                else if (smp.Contains(a.LeaveCode, StringComparer.OrdinalIgnoreCase))
                {
                    if (week < 6) smpAmount += awe * s.Decimal("smpHigherRate", 0.90m) / 7m;
                    else if (week < 39) smpAmount += Math.Min(s.Decimal("smpWeeklyRate", 194.32m), awe * 0.90m) / 7m;
                }
                else if (spp.Contains(a.LeaveCode, StringComparer.OrdinalIgnoreCase) && week < 2)
                    sppAmount += Math.Min(s.Decimal("sppWeeklyRate", 194.32m), awe * 0.90m) / 7m;
            }
        }
        if (sspDays > 0)
        {
            var weekly = Math.Min(s.Decimal("sspWeeklyRate", 123.25m), awe * s.Decimal("sspEarningsRate", 0.80m));
            result.Add(new("SSP", "Statutory Sick Pay", PayComponentType.Earning, Money(weekly / 5m * sspDays), $"{sspDays:0.#} qualifying day(s) at {weekly:N2} a week"));
        }
        if (smpAmount > 0) result.Add(new("SMP", "Statutory Maternity Pay", PayComponentType.Earning, Money(smpAmount), $"Average weekly earnings {awe:N2}; reclaim 92% (103% for small employers) from HMRC"));
        if (sppAmount > 0) result.Add(new("SPP", "Statutory Paternity Pay", PayComponentType.Earning, Money(sppAmount), "Reclaim 92% (103% for small employers) from HMRC"));
        return result;
    }

    private static int CountWeekdays(DateOnly from, DateOnly to)
    {
        var n = 0;
        for (var d = from; d <= to; d = d.AddDays(1)) if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) n++;
        return n;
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
