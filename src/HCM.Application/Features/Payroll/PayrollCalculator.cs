using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Leave;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

public interface IPayrollCalculator
{
    /// <summary>Calculates payslips for every eligible employee of the run's legal entity (or the given employees).</summary>
    Task<IReadOnlyList<PayslipInput>> CalculateAsync(PayrollRun run, IReadOnlyCollection<Guid>? employeeIds, CancellationToken ct);
    Task<EndOfServiceResult> EndOfServiceAsync(Employee employee, DateOnly lastWorkingDate, TerminationType type, CancellationToken ct);
}

public sealed class PayrollCalculator(
    IReadStore db, IExpressionEvaluator evaluator, IPayrollCountryRuleRegistry countryRules, IWorkCalendarService calendar,
    ISettingsResolver settingsResolver, IFieldEncryptor encryptor, ILeaveBalanceService leaveBalances) : IPayrollCalculator
{
    public async Task<IReadOnlyList<PayslipInput>> CalculateAsync(PayrollRun run, IReadOnlyCollection<Guid>? employeeIds, CancellationToken ct)
    {
        var le = await db.Query<LegalEntity>().FirstAsync(l => l.Id == run.LegalEntityId, ct);
        // Dated statutory parameters (country, then company) in force at the end of the period.
        var statutoryJson = await StatutoryParameters.ForAsync(db, le.CountryCode, le.Id, run.PeriodEnd, ct);
        var settings = await settingsResolver.GetAsync<PayrollSettings>("payroll.general", new SettingContext(le.CountryCode, le.Id), ct);
        var attendanceSettings = await settingsResolver.GetAsync<AttendanceSettings>("attendance.general", new SettingContext(le.CountryCode, le.Id), ct);
        var components = (await db.Query<PayComponent>().Where(c => c.IsActive).ToListAsync(ct))
            .Where(c => c.CountryCode is null || c.CountryCode == le.CountryCode).OrderBy(c => c.CalculationOrder).ToList();
        var rule = countryRules.Resolve(le.CountryCode) ?? new NoStatutoryRule(le.CountryCode);

        var query = db.Query<Employee>()
            .Include(e => e.SalaryHistory).ThenInclude(s => s.Components).Include(e => e.BankAccounts).Include(e => e.Dimensions).Include(e => e.JobHistory)
            .Include(e => e.SecondaryAssignments)
            // Everyone who worked for this company during the period: those moving in or out mid-month are paid by each company for its own days,
            // and people on a host-paid assignment here are paid their share of time.
            .Where(e => (e.LegalEntityId == run.LegalEntityId || e.JobHistory.Any(j => j.LegalEntityId == run.LegalEntityId && j.EffectiveFrom <= run.PeriodEnd
                    && (j.EffectiveTo == null || j.EffectiveTo >= run.PeriodStart))
                    || e.SecondaryAssignments.Any(a => a.PaidByHost && a.LegalEntityId == run.LegalEntityId && a.StartDate <= run.PeriodEnd
                        && (a.EndDate == null || a.EndDate >= run.PeriodStart)))
                && e.HireDate <= run.PeriodEnd && (e.LastWorkingDate == null || e.LastWorkingDate >= run.PeriodStart));
        if (run.RunType != PayrollRunType.FinalSettlement) query = query.Where(e => e.Status != EmploymentStatus.Terminated || e.LastWorkingDate >= run.PeriodStart);
        if (employeeIds is { Count: > 0 }) query = query.Where(e => employeeIds.Contains(e.Id));
        var employees = await query.ToListAsync(ct);
        var ids = employees.Select(e => e.Id).ToList();

        // Bulk-load period inputs.
        var allocations = (await db.Query<CostAllocation>().Where(a => ids.Contains(a.EmployeeId) && a.EffectiveFrom <= run.PeriodEnd
                && (a.EffectiveTo == null || a.EffectiveTo >= run.PeriodEnd)).ToListAsync(ct))
            .GroupBy(a => a.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.EffectiveFrom).First().Splits);
        var unpaidTypes = await db.Query<LeaveType>().Where(t => !t.IsPaid).Select(t => t.Id).ToListAsync(ct);
        var leaves = await db.Query<LeaveRequest>().Where(r => ids.Contains(r.EmployeeId) && r.Status == WorkflowStatus.Approved && unpaidTypes.Contains(r.LeaveTypeId)
            && r.StartDate <= run.PeriodEnd && r.EndDate >= run.PeriodStart).ToListAsync(ct);
        // Every approved absence in the period, by leave type code, for statutory pay (sick, maternity, paternity) in the country rules.
        var absences = (await (from r in db.Query<LeaveRequest>() join t in db.Query<LeaveType>() on r.LeaveTypeId equals t.Id
                               where ids.Contains(r.EmployeeId) && r.Status == WorkflowStatus.Approved && r.StartDate <= run.PeriodEnd && r.EndDate >= run.PeriodStart
                               select new { r.EmployeeId, t.Code, t.IsPaid, r.StartDate, r.EndDate, r.Days }).ToListAsync(ct))
            .ToLookup(a => a.EmployeeId, a => new AbsenceSpan(a.Code, a.IsPaid, a.StartDate, a.EndDate, a.Days));
        var attendance = await db.Query<AttendanceRecord>().Where(a => ids.Contains(a.EmployeeId) && a.WorkDate >= run.PeriodStart && a.WorkDate <= run.PeriodEnd)
            .Select(a => new { a.EmployeeId, a.WorkDate, a.Status, a.ApprovedOvertimeMinutes, a.OvertimeMinutes, a.NightOvertimeMinutes, a.IsRestDay, a.WorkedMinutes, a.ShiftId }).ToListAsync(ct);
        var otRules = await db.Query<OvertimeRule>().Where(r => r.IsActive).ToListAsync(ct);
        var shifts = await db.Query<Shift>().ToDictionaryAsync(s => s.Id, ct);
        var adjustments = await db.Query<PayrollAdjustment>().Where(a => ids.Contains(a.EmployeeId) && a.Year == run.Year && a.Month == run.Month
            && (a.ProcessedInRunId == null || a.ProcessedInRunId == run.Id) && (a.LegalEntityId == null || a.LegalEntityId == run.LegalEntityId)).ToListAsync(ct);
        var loans = await db.Query<Loan>().Include(l => l.Repayments).Where(l => ids.Contains(l.EmployeeId) && l.LoanStatus == LoanStatus.Active).ToListAsync(ct);

        // Year-to-date (financial year) for progressive tax.
        var fyStartMonth = rule.TaxYearStartMonth ?? settings.FinancialYearStartMonth;
        var fyStartYear = run.Month >= fyStartMonth ? run.Year : run.Year - 1;
        var fyStart = new DateOnly(fyStartYear, fyStartMonth, 1);
        var taxCodes = rule.IncomeTaxCodes.Count > 0 ? rule.IncomeTaxCodes : ["TDS"];
        var monthIndex = (run.Year * 12 + run.Month) - (fyStart.Year * 12 + fyStart.Month) + 1;
        // Employee tax profiles for the tax year (UK tax code and student loans, Indian regime and declarations, US W-4).
        // Pay and tax to date carry across companies in the same country (an inter-company transfer within the tax year).
        var sameCountry = await db.Query<LegalEntity>().Where(l => l.CountryCode == le.CountryCode).Select(l => l.Id).ToListAsync(ct);
        var taxProfiles = await db.Query<EmployeeTaxProfile>().Where(p => ids.Contains(p.EmployeeId) && p.TaxYear == fyStartYear).ToDictionaryAsync(p => p.EmployeeId, ct);
        var ytd = await (from p in db.Query<Payslip>()
                         join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                         where ids.Contains(p.EmployeeId) && r.Id != run.Id && sameCountry.Contains(r.LegalEntityId) && !p.IsOnHold
                               && (r.RunStatus == PayrollRunStatus.Locked || r.RunStatus == PayrollRunStatus.Published)
                               && r.PeriodStart >= fyStart && r.PeriodEnd < run.PeriodStart
                         select new { p.EmployeeId, Lines = p.Lines.Select(l => new { l.ComponentCode, l.Type, l.Amount, l.IsTaxable }) }).ToListAsync(ct);

        var calendarData = await calendar.GetAsync(le.CountryCode, null, run.PeriodStart, run.PeriodEnd, ct);
        var periodDays = run.PeriodEnd.DayNumber - run.PeriodStart.DayNumber + 1;
        var workingDaysInPeriod = new DateRange(run.PeriodStart, run.PeriodEnd).Days()
            .Count(d => !calendarData.WeekendDays.Contains(d.DayOfWeek) && !calendarData.Holidays.Contains(d));
        decimal basisDays = settings.WorkingDaysBasis switch
        {
            "working" => workingDaysInPeriod,
            "fixed30" => settings.FixedDaysPerMonth,
            _ => periodDays
        };

        var results = new List<PayslipInput>();
        foreach (var e in employees)
        {
            var warnings = new List<string>();
            var salarySegments = e.SalaryHistory.Where(s => s.EffectiveFrom <= run.PeriodEnd && (s.EffectiveTo == null || s.EffectiveTo >= run.PeriodStart)).OrderBy(s => s.EffectiveFrom).ToList();
            if (salarySegments.Count == 0) { warnings.Add("No salary effective in period."); continue; }

            // Days not employed in the period (joiners/leavers) and LOP.
            var employedFrom = e.HireDate > run.PeriodStart ? e.HireDate : run.PeriodStart;
            var employedTo = e.LastWorkingDate is not null && e.LastWorkingDate < run.PeriodEnd ? e.LastWorkingDate.Value : run.PeriodEnd;
            // Only the days spent with this company (job records in it) are paid by it.
            var hosted = e.SecondaryAssignments.Where(a => a.PaidByHost && a.LegalEntityId == run.LegalEntityId && a.Overlaps(run.PeriodStart, run.PeriodEnd)).ToList();
            var isHome = e.JobHistory.Count > 0
                ? e.JobHistory.Any(j => j.LegalEntityId == run.LegalEntityId && j.EffectiveFrom <= run.PeriodEnd && (j.EffectiveTo == null || j.EffectiveTo >= run.PeriodStart))
                : e.LegalEntityId == run.LegalEntityId;
            // Share of a full-time salary this company pays, averaged over the window: the host its assignments' FTE, the home company the rest.
            Func<DateOnly, decimal> share = d => 1m - e.HostPaidFte(d);
            if (!isHome)
            {
                if (hosted.Count == 0) continue;
                var hostFrom = hosted.Min(a => a.StartDate);
                var hostTo = hosted.Any(a => a.EndDate is null) ? run.PeriodEnd : hosted.Max(a => a.EndDate!.Value);
                if (hostFrom > employedFrom) employedFrom = hostFrom;
                if (hostTo < employedTo) employedTo = hostTo;
                if (employedTo < employedFrom) continue;
                share = d => hosted.Where(a => a.IsActiveOn(d)).Sum(a => a.Fte);
            }
            else if (e.JobHistory.Count > 0)
            {
                var here = e.JobHistory.Where(j => j.LegalEntityId == run.LegalEntityId && j.EffectiveFrom <= run.PeriodEnd && (j.EffectiveTo == null || j.EffectiveTo >= run.PeriodStart)).ToList();
                var segFrom = here.Min(j => j.EffectiveFrom);
                var segTo = here.Any(j => j.EffectiveTo == null) ? run.PeriodEnd : here.Max(j => j.EffectiveTo!.Value);
                if (segFrom > employedFrom) employedFrom = segFrom;
                if (segTo < employedTo) employedTo = segTo;
                if (employedFrom > run.PeriodStart || employedTo < run.PeriodEnd)
                    if (e.JobHistory.Any(j => j.LegalEntityId != run.LegalEntityId && j.EffectiveFrom <= run.PeriodEnd && (j.EffectiveTo == null || j.EffectiveTo >= run.PeriodStart)))
                        warnings.Add($"Company transfer: paid here for {employedFrom:dd MMM}–{employedTo:dd MMM}.");
                if (employedTo < employedFrom) continue;
            }
            var employedDays = employedTo.DayNumber - employedFrom.DayNumber + 1;
            var notEmployedFraction = 1m - (decimal)employedDays / periodDays;

            decimal lopDays = 0;
            if (settings.DeductUnpaidLeave)
                foreach (var l in leaves.Where(l => l.EmployeeId == e.Id))
                {
                    var overlapDays = Math.Max(0, Math.Min(l.EndDate.DayNumber, employedTo.DayNumber) - Math.Max(l.StartDate.DayNumber, employedFrom.DayNumber) + 1);
                    var total = l.EndDate.DayNumber - l.StartDate.DayNumber + 1;
                    lopDays += total == 0 ? 0 : l.Days * overlapDays / total;
                }
            var empAttendance = attendance.Where(a => a.EmployeeId == e.Id && a.WorkDate >= employedFrom && a.WorkDate <= employedTo).ToList();
            if (settings.DeductAbsences)
            {
                lopDays += empAttendance.Count(a => a.Status == AttendanceStatus.Absent);
                lopDays += empAttendance.Count(a => a.Status == AttendanceStatus.HalfDay) * 0.5m;
            }
            if (settings.IncludeLatePenalties && !string.IsNullOrWhiteSpace(attendanceSettings.LatePenaltyExpression))
            {
                var lateCount = empAttendance.Count(a => a.Status == AttendanceStatus.Late);
                var penalty = evaluator.EvaluateDecimal(attendanceSettings.LatePenaltyExpression!, new Dictionary<string, object?> { ["lateCount"] = lateCount });
                if (penalty > 0) { lopDays += penalty; warnings.Add($"Late penalty {penalty:0.##} day(s) for {lateCount} late arrival(s)."); }
            }

            var payableBasis = basisDays * (1 - notEmployedFraction);
            var paidDays = Math.Max(0, payableBasis - lopDays);
            var paidFraction = basisDays == 0 ? 0 : paidDays / basisDays;

            // Monthly (unprorated) component amounts, weighted across salary segments by days.
            var monthly = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            // Weighted over the days actually employed here, so a joiner, leaver or company transfer is prorated once (by paid days), not twice.
            var windowSegments = salarySegments.Where(sg => sg.EffectiveFrom <= employedTo && (sg.EffectiveTo == null || sg.EffectiveTo >= employedFrom)).ToList();
            if (windowSegments.Count == 0) windowSegments = [salarySegments[^1]];
            salarySegments = windowSegments;
            foreach (var seg in salarySegments)
            {
                var segFrom = seg.EffectiveFrom > employedFrom ? seg.EffectiveFrom : employedFrom;
                var segTo = seg.EffectiveTo is not null && seg.EffectiveTo < employedTo ? seg.EffectiveTo.Value : employedTo;
                var weight = (decimal)(segTo.DayNumber - segFrom.DayNumber + 1) / employedDays;
                if (salarySegments.Count == 1) weight = 1;
                foreach (var c in seg.Components) monthly[c.ComponentCode] = monthly.GetValueOrDefault(c.ComponentCode) + c.Amount * weight;
            }
            // Second-company assignments paid by the host: scale the monthly amounts to this company's share of the employee's time.
            if (!isHome || e.SecondaryAssignments.Any(a => a.PaidByHost && a.Overlaps(employedFrom, employedTo)))
            {
                decimal totalShare = 0;
                for (var d = employedFrom; d <= employedTo; d = d.AddDays(1)) totalShare += share(d);
                var factor = Math.Clamp(totalShare / employedDays, 0, 1);
                foreach (var k in monthly.Keys.ToList()) monthly[k] *= factor;
                warnings.Add(isHome
                    ? $"Second-company assignment: {(1 - factor):P0} of salary is paid by the host company."
                    : $"Host company for a second-company assignment: pays {factor:P0} of salary for {employedFrom:dd MMM}–{employedTo:dd MMM}.");
            }
            var currency = salarySegments[^1].Currency;
            if (!string.Equals(currency, run.Currency, StringComparison.OrdinalIgnoreCase)) warnings.Add($"Salary currency {currency} differs from run currency {run.Currency}.");

            // Overtime hours by day type.
            var otRule = otRules.FirstOrDefault(r => r.LegalEntityId == e.LegalEntityId) ?? otRules.FirstOrDefault(r => r.LegalEntityId == null);
            // otNight is the part of the hours above worked at night; otNightTop is what the night rate adds on top of the day's own rate.
            decimal otWorkday = 0, otWeekend = 0, otHoliday = 0, otNight = 0, otNightTop = 0, payWorkday = 0, payWeekend = 0, payHoliday = 0;
            var monthlyCap = otRule is { MaxMonthlyMinutes: > 0 } ? otRule.MaxMonthlyMinutes : int.MaxValue;
            int paidOvertime = 0, cutOvertime = 0;
            foreach (var a in empAttendance.Where(a => a.ApprovedOvertimeMinutes > 0).OrderBy(a => a.WorkDate))
            {
                // The monthly limit counts in date order: minutes beyond it are not paid.
                var minutes = Math.Min(a.ApprovedOvertimeMinutes, monthlyCap - paidOvertime);
                paidOvertime += minutes;
                cutOvertime += a.ApprovedOvertimeMinutes - minutes;
                if (minutes == 0) continue;
                var hours = minutes / 60m;
                var shift = a.ShiftId is null ? null : shifts.GetValueOrDefault(a.ShiftId.Value);
                var isWeekend = a.IsRestDay ?? (shift is { WeeklyOffDays.Count: > 0 } ? shift.WeeklyOffDays.Contains(a.WorkDate.DayOfWeek) : calendarData.WeekendDays.Contains(a.WorkDate.DayOfWeek));
                var isHoliday = calendarData.Holidays.Contains(a.WorkDate);
                // The day's shift may have its own overtime rule; the rates given to formulas are averages weighted by hours, so mixed rules pay exactly.
                var dayRule = shift?.OvertimeRuleId is { } ruleId ? otRules.FirstOrDefault(r => r.Id == ruleId) ?? otRule : otRule;
                var rate = dayRule?.MultiplierFor(isWeekend, isHoliday) ?? (isHoliday ? 2m : isWeekend ? 1.5m : 1.25m);
                if (isHoliday) { otHoliday += hours; payHoliday += hours * rate; }
                else if (isWeekend) { otWeekend += hours; payWeekend += hours * rate; }
                else { otWorkday += hours; payWorkday += hours * rate; }
                if (a.NightOvertimeMinutes <= 0 || a.OvertimeMinutes <= 0) continue;
                var night = hours * a.NightOvertimeMinutes / a.OvertimeMinutes;
                otNight += night;
                otNightTop += night * Math.Max(0, (dayRule?.NightMultiplier ?? 0) - rate);
            }
            var rateWorkday = otWorkday > 0 ? payWorkday / otWorkday : otRule?.WorkdayMultiplier ?? 1.25m;
            var rateWeekend = otWeekend > 0 ? payWeekend / otWeekend : otRule?.WeekendMultiplier ?? 1.5m;
            var rateHoliday = otHoliday > 0 ? payHoliday / otHoliday : otRule?.HolidayMultiplier ?? 2m;
            if (cutOvertime > 0) warnings.Add($"Approved overtime is over the monthly limit of {monthlyCap / 60m:0.#} h: {cutOvertime / 60m:0.##} h not paid.");
            // Days attended on a shift with an allowance, and night shifts attended, for pay components.
            var attended = empAttendance.Where(a => a.WorkedMinutes > 0 && a.ShiftId is not null).Select(a => shifts.GetValueOrDefault(a.ShiftId!.Value)).OfType<Shift>().ToList();

            var values = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            var vars = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                ["WORKING_DAYS"] = basisDays, ["PAID_DAYS"] = paidDays, ["LOP_DAYS"] = lopDays, ["PERIOD_DAYS"] = periodDays, ["CAL_WORKING_DAYS"] = workingDaysInPeriod,
                ["OT_HOURS"] = otWorkday, ["OT_HOURS_WEEKEND"] = otWeekend, ["OT_HOURS_HOLIDAY"] = otHoliday,
                ["OT_RATE"] = rateWorkday, ["OT_RATE_WEEKEND"] = rateWeekend, ["OT_RATE_HOLIDAY"] = rateHoliday,
                ["OT_HOURS_NIGHT"] = otNight, ["OT_NIGHT_EXTRA"] = otNightTop, ["SHIFT_ALLOWANCE"] = attended.Sum(s => s.AllowancePerDay), ["NIGHT_SHIFTS"] = attended.Count(s => s.CrossesMidnight),
                ["OT_DIVISOR"] = settings.OvertimeHourlyDivisor, ["YEARS_OF_SERVICE"] = e.YearsOfService(run.PeriodEnd), ["AGE"] = e.AgeOn(run.PeriodEnd) ?? 0,
                ["IS_NATIONAL"] = string.Equals(e.Nationality, le.CountryCode, StringComparison.OrdinalIgnoreCase)
            };
            foreach (var (k, v) in monthly) vars[$"MONTHLY_{k}"] = v;

            var lines = new List<PayslipLineInput>();
            foreach (var comp in components)
            {
                decimal amount;
                switch (comp.Method)
                {
                    case CalculationMethod.Fixed:
                    case CalculationMethod.Input:
                        if (!monthly.TryGetValue(comp.Code, out var m)) continue;
                        amount = comp.IsProrated ? m * paidFraction : m;
                        break;
                    case CalculationMethod.PercentOfComponent:
                        amount = values.GetValueOrDefault(comp.BaseComponentCode!) * (comp.Percentage ?? 0) / 100m;
                        break;
                    case CalculationMethod.Formula:
                        foreach (var (k, v) in values) vars[k] = v;
                        vars["GROSS"] = values.Where(v => components.Any(c => c.Code == v.Key && c.Type == PayComponentType.Earning)).Sum(v => v.Value);
                        try { amount = evaluator.EvaluateDecimal(comp.Formula!, vars); }
                        catch (DomainException ex) { warnings.Add($"{comp.Code}: {ex.Message}"); continue; }
                        if (comp.IsProrated && monthly.ContainsKey(comp.Code)) amount *= paidFraction;
                        break;
                    case CalculationMethod.Attendance:
                        // Overtime pay: hourly rate from base component × hours × multipliers.
                        var baseAmount = monthly.GetValueOrDefault(settings.OvertimeBaseComponent);
                        var hourly = settings.OvertimeHourlyDivisor == 0 ? 0 : baseAmount / settings.OvertimeHourlyDivisor;
                        amount = hourly * (payWorkday + payWeekend + payHoliday + otNightTop);
                        break;
                    default: continue;
                }
                amount = comp.ApplyRounding(amount);
                if (amount == 0) continue;
                values[comp.Code] = amount;
                lines.Add(new PayslipLineInput(comp.Code, comp.Name.Resolve("en"), comp.Type, amount, comp.IsTaxable, comp.PayslipOrder, comp.GlAccount));
            }

            // One-off adjustments.
            // A host company pays only the adjustments raised for it; loans and the final settlement stay with the home company.
            foreach (var adj in adjustments.Where(a => a.EmployeeId == e.Id && (isHome || a.LegalEntityId == run.LegalEntityId)))
            {
                var comp = components.FirstOrDefault(c => c.Code == adj.ComponentCode);
                var type = comp?.Type ?? (adj.Amount >= 0 ? PayComponentType.Earning : PayComponentType.Deduction);
                var amount = type == PayComponentType.Deduction ? Math.Abs(adj.Amount) : adj.Amount;
                lines.Add(new PayslipLineInput(adj.ComponentCode, comp?.Name.Resolve("en") ?? adj.Reason, type, Math.Round(amount, settings.RoundingDecimals), comp?.IsTaxable ?? true,
                    comp?.PayslipOrder ?? 500, comp?.GlAccount, adj.IsRetro ? $"Retro {adj.RetroFrom:yyyy-MM-dd}–{adj.RetroTo:yyyy-MM-dd}: {adj.Reason}" : adj.Reason));
                values[adj.ComponentCode] = values.GetValueOrDefault(adj.ComponentCode) + amount;
            }

            // Loan installments.
            foreach (var loan in loans.Where(l => l.EmployeeId == e.Id && isHome))
            {
                var due = loan.InstallmentDue(run.Year, run.Month);
                if (due > 0) lines.Add(new PayslipLineInput("LOAN", $"{loan.LoanType} installment", PayComponentType.Deduction, due, false, 900, null, $"Outstanding {loan.Outstanding - due:N2}"));
            }

            // Final settlement: end-of-service benefit and leave encashment.
            if (run.RunType == PayrollRunType.FinalSettlement && e.LastWorkingDate is not null && isHome)
            {
                var eos = await EndOfServiceAsync(e, e.LastWorkingDate.Value, e.TerminationType ?? TerminationType.Resignation, ct);
                if (eos.Amount > 0) lines.Add(new PayslipLineInput("EOS", "End of service benefit", PayComponentType.Earning, eos.Amount, false, 800, null, eos.Breakdown));
                var balances = await leaveBalances.GetBalancesAsync(e.Id, e.LastWorkingDate.Value.Year, "en", ct);
                // Only leave types whose policy pays out unused days on exit.
                var encashable = balances.Where(b => b.IsPaid && b.IsBalanceTracked && b.EncashOnExit && b.Available > 0).Sum(b => b.Available);
                if (encashable > 0)
                {
                    var dailyBasic = monthly.GetValueOrDefault(settings.OvertimeBaseComponent) * 12m / 365m;
                    lines.Add(new PayslipLineInput("LEAVE_ENCASH", "Leave encashment", PayComponentType.Earning, Math.Round(dailyBasic * encashable, settings.RoundingDecimals), true, 810, null, $"{encashable:0.##} day(s)"));
                }
            }

            // Statutory deductions via country rule.
            var taxable = lines.Where(l => l.Type == PayComponentType.Earning && l.IsTaxable).Sum(l => l.Amount);
            var empYtd = ytd.Where(y => y.EmployeeId == e.Id).SelectMany(y => y.Lines).ToList();
            var context = new PayrollCalculationContext(e.Id, le.CountryCode, e.Nationality, run.PeriodStart, run.PeriodEnd, monthIndex, e.HireDate,
                e.AgeOn(run.PeriodEnd), e.YearsOfService(run.PeriodEnd), values, components, taxable,
                empYtd.Where(l => l.Type == PayComponentType.Earning && l.IsTaxable).Sum(l => l.Amount), empYtd.Where(l => taxCodes.Contains(l.ComponentCode)).Sum(l => l.Amount),
                statutoryJson, e.HomeAddress?.State, taxProfiles.GetValueOrDefault(e.Id)?.ToTaxData(), e.StatutoryProfile, absences[e.Id].ToList(),
                monthly.Where(m => components.Any(c => c.Code == m.Key && c.Type == PayComponentType.Earning && c.IsRecurring)).Sum(m => m.Value),
                ytd.Where(y => y.EmployeeId == e.Id).Select(y => (IReadOnlyDictionary<string, decimal>)y.Lines.Where(l => l.Type == PayComponentType.Earning)
                    .GroupBy(l => l.ComponentCode).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount))).ToList());
            var statutory = rule.CalculateStatutory(context);
            warnings.AddRange(rule.Warnings(context));
            foreach (var s in statutory)
                lines.Add(new PayslipLineInput(s.Code, s.Name, s.Type, Math.Round(s.Amount, settings.RoundingDecimals, MidpointRounding.AwayFromZero), false, 700, null, s.Note));

            var net = lines.Where(l => l.Type == PayComponentType.Earning).Sum(l => l.Amount) - lines.Where(l => l.Type == PayComponentType.Deduction).Sum(l => l.Amount);
            if (net < 0) warnings.Add("Net pay is negative.");
            var bank = e.PrimaryBankAccount;
            if (bank is null) warnings.Add("No primary bank account.");

            results.Add(new PayslipInput(e.Id, e.EmployeeNumber, e.DisplayName, e.DepartmentId, e.CostCenterId, currency, basisDays, Math.Round(paidDays, 2), Math.Round(lopDays, 2),
                Math.Round(otWorkday + otWeekend + otHoliday, 2), bank?.BankName, bank?.AccountNumber, bank?.Iban, bank?.RoutingCode, lines,
                warnings.Count == 0 ? null : string.Join(" ", warnings), e.Dimensions.Select(d => d.DimensionValueId).ToList(), allocations.GetValueOrDefault(e.Id)));
        }
        return results;
    }

    public async Task<EndOfServiceResult> EndOfServiceAsync(Employee employee, DateOnly lastWorkingDate, TerminationType type, CancellationToken ct)
    {
        var rule = countryRules.Resolve(employee.CountryCode) ?? new NoStatutoryRule(employee.CountryCode);
        var settings = await settingsResolver.GetAsync<PayrollSettings>("payroll.general", new SettingContext(employee.CountryCode, employee.LegalEntityId), ct);
        var salary = employee.CurrentSalary(lastWorkingDate) ?? employee.SalaryHistory.OrderByDescending(s => s.EffectiveFrom).FirstOrDefault()
                     ?? throw new DomainException("Employee has no salary history.");
        var gratuityCodes = await db.Query<PayComponent>().Where(c => c.CountsForGratuity).Select(c => c.Code).ToListAsync(ct);
        var basic = gratuityCodes.Count > 0 ? salary.Components.Where(c => gratuityCodes.Contains(c.ComponentCode)).Sum(c => c.Amount) : salary.AmountOf(settings.OvertimeBaseComponent);
        var unpaidTypes = await db.Query<LeaveType>().Where(t => !t.IsPaid).Select(t => t.Id).ToListAsync(ct);
        var contractType = employee.CurrentContract(lastWorkingDate)?.ContractType ?? ContractType.Unlimited;

        // Brought-forward service and gratuity already paid (openings, advances).
        var opening = await db.Query<GratuityOpening>().FirstOrDefaultAsync(o => o.EmployeeId == employee.Id, ct);
        var serviceFrom = opening?.ServiceFrom is { } from && from < employee.HireDate ? from : employee.HireDate;
        // A transfer that settled gratuity restarts service; amounts paid before it belong to the settled period.
        var restart = await db.Query<InterCompanyTransfer>().Where(t => t.EmployeeId == employee.Id && t.Mode == TransferServiceMode.SettleAndRestart
            && t.EffectiveDate <= lastWorkingDate).OrderByDescending(t => t.EffectiveDate).Select(t => (DateOnly?)t.EffectiveDate).FirstOrDefaultAsync(ct);
        if (restart is { } r0 && r0 > serviceFrom)
        {
            serviceFrom = r0;
            if (opening is not null && opening.AsOfDate < r0) opening = null;
        }
        var unpaidDays = await db.Query<LeaveRequest>().Where(r => r.EmployeeId == employee.Id && r.Status == WorkflowStatus.Approved && unpaidTypes.Contains(r.LeaveTypeId)
            && r.StartDate <= lastWorkingDate && r.EndDate >= serviceFrom).SumAsync(r => r.Days, ct);

        // The company's own scheme, when one is in force for the company or its country, replaces the statutory award.
        var scheme = (await db.Query<GratuityRule>().Where(g => g.IsActive && g.CountryCode == employee.CountryCode && g.EffectiveFrom <= lastWorkingDate
                && (g.LegalEntityId == null || g.LegalEntityId == employee.LegalEntityId)).ToListAsync(ct))
            .OrderByDescending(g => g.LegalEntityId is not null).ThenByDescending(g => g.EffectiveFrom).FirstOrDefault();
        EndOfServiceResult result;
        if (scheme is not null)
        {
            var schemeBase = scheme.BaseComponents.Count > 0 ? salary.Components.Where(c => scheme.BaseComponents.Contains(c.ComponentCode)).Sum(c => c.Amount) : basic;
            result = scheme.Calculate(serviceFrom, lastWorkingDate, unpaidDays, schemeBase, salary.MonthlyGross, type);
        }
        else
        {
            result = rule.CalculateEndOfService(new EndOfServiceContext(employee.CountryCode, serviceFrom, lastWorkingDate, basic, salary.MonthlyGross, type, contractType,
                unpaidDays, await StatutoryParameters.ForAsync(db, employee.CountryCode, employee.LegalEntityId, lastWorkingDate, ct), employee.AgeOn(lastWorkingDate)));
        }
        if (opening is { AlreadyPaid: > 0 } && result.Amount > 0)
        {
            var net = Math.Max(0, result.Amount - opening.AlreadyPaid);
            result = result with { Amount = net, Breakdown = $"{result.Breakdown} Less already paid {opening.AlreadyPaid:N2} = {net:N2}." };
        }
        return result;
    }
}

internal static class PayrollJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
