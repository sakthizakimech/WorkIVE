using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Settings;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Leave;

/// <summary>Posts accrual credits for a period. Idempotent per employee/type/period (reference = period key).</summary>
[RequirePermission(Permissions.Leave.AccrualRun), RequireModule(Modules.Leave)]
public sealed record RunLeaveAccrualCommand(int Year, int Month) : ICommand<int>;

internal sealed class RunLeaveAccrualHandler(IReadStore db, IRepository<LeaveLedgerEntry> ledger, ITenantContext tenant, ILeaveBalanceService balances, ILogger<RunLeaveAccrualHandler> logger)
    : IRequestHandler<RunLeaveAccrualCommand, int>
{
    public async Task<int> Handle(RunLeaveAccrualCommand c, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        var periodStart = new DateOnly(c.Year, c.Month, 1);
        var periodEnd = periodStart.AddMonths(1).AddDays(-1);
        var employees = await db.Query<Employee>().Where(e => e.Status != EmploymentStatus.Terminated || e.LastWorkingDate >= periodStart).Where(e => e.HireDate <= periodEnd).ToListAsync(ct);
        var types = await db.Query<LeaveType>().Where(t => t.IsActive && t.IsBalanceTracked).ToListAsync(ct);
        var referenceKey = DeterministicGuid($"accrual:{c.Year}:{c.Month}");
        var already = (await db.Query<LeaveLedgerEntry>().Where(l => l.ReferenceId == referenceKey).Select(l => new { l.EmployeeId, l.LeaveTypeId }).ToListAsync(ct))
            .Select(x => (x.EmployeeId, x.LeaveTypeId)).ToHashSet();
        var annualKey = DeterministicGuid($"accrual:{c.Year}:annual");
        var annualDone = (await db.Query<LeaveLedgerEntry>().Where(l => l.ReferenceId == annualKey).Select(l => new { l.EmployeeId, l.LeaveTypeId }).ToListAsync(ct))
            .Select(x => (x.EmployeeId, x.LeaveTypeId)).ToHashSet();
        var posted = 0;
        foreach (var e in employees)
        {
            foreach (var t in types.Where(t => t.AppliesTo(e.CountryCode, e.LegalEntityId) && (t.GenderRestriction is null || t.GenderRestriction == e.Gender)))
            {
                var policy = await balances.ResolvePolicyAsync(e, t.Id, periodEnd, ct);
                if (policy is null) continue;
                decimal credit;
                Guid reference;
                if (policy.AccrualFrequency == AccrualFrequency.Monthly)
                {
                    if (already.Contains((e.Id, t.Id))) continue;
                    credit = LeaveAccrualCalculator.CreditForPeriod(policy, periodStart, periodEnd, e.HireDate, e.LastWorkingDate, e.YearsOfService(periodEnd));
                    reference = referenceKey;
                }
                else if (policy.AccrualFrequency == AccrualFrequency.Quarterly)
                {
                    if (c.Month % 3 != 1) continue;
                    var qKey = DeterministicGuid($"accrual:{c.Year}:q{(c.Month - 1) / 3 + 1}");
                    if (await db.Query<LeaveLedgerEntry>().AnyAsync(l => l.ReferenceId == qKey && l.EmployeeId == e.Id && l.LeaveTypeId == t.Id, ct)) continue;
                    credit = LeaveAccrualCalculator.CreditForPeriod(policy, periodStart, periodStart.AddMonths(3).AddDays(-1), e.HireDate, e.LastWorkingDate, e.YearsOfService(periodEnd));
                    reference = qKey;
                }
                else if (policy.AccrualFrequency == AccrualFrequency.AnnualUpfront)
                {
                    // Upfront credit in January or on the hire month for new joiners (pro-rated).
                    if (annualDone.Contains((e.Id, t.Id))) continue;
                    if (c.Month != 1 && !(e.HireDate.Year == c.Year && e.HireDate.Month == c.Month)) continue;
                    credit = LeaveAccrualCalculator.CreditForPeriod(policy, new DateOnly(c.Year, 1, 1), new DateOnly(c.Year, 12, 31), e.HireDate, e.LastWorkingDate, e.YearsOfService(periodEnd));
                    reference = annualKey;
                }
                else continue;

                if (policy.MaxBalanceCap is { } cap)
                {
                    var current = await db.Query<LeaveLedgerEntry>().Where(l => l.EmployeeId == e.Id && l.LeaveTypeId == t.Id && l.Year == c.Year).SumAsync(l => l.Amount, ct);
                    credit = Math.Max(0, Math.Min(credit, cap - current));
                }
                if (credit <= 0) continue;
                await ledger.AddAsync(LeaveLedgerEntry.Create(tenantId, e.Id, t.Id, c.Year, periodEnd, LeaveLedgerEntryType.Accrual, credit, reference, $"Accrual {c.Year}-{c.Month:00}"), ct);
                posted++;
            }
        }
        logger.LogInformation("Leave accrual {Year}-{Month}: {Count} credits posted for tenant {TenantId}", c.Year, c.Month, posted, tenantId);
        return posted;
    }

    internal static Guid DeterministicGuid(string key)
    {
        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        return new Guid(hash);
    }
}

/// <summary>Year-end: carry forward balances (capped) into the next year and expire the remainder.</summary>
[RequirePermission(Permissions.Leave.AccrualRun), RequireModule(Modules.Leave)]
public sealed record RunYearEndCarryForwardCommand(int FromYear) : ICommand<int>;

internal sealed class RunYearEndCarryForwardHandler(IReadStore db, IRepository<LeaveLedgerEntry> ledger, ITenantContext tenant, ILeaveBalanceService balances) : IRequestHandler<RunYearEndCarryForwardCommand, int>
{
    public async Task<int> Handle(RunYearEndCarryForwardCommand c, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        var key = RunLeaveAccrualHandler.DeterministicGuid($"carry:{c.FromYear}");
        if (await db.Query<LeaveLedgerEntry>().AnyAsync(l => l.ReferenceId == key, ct)) throw new ConflictException($"Year-end for {c.FromYear} has already been processed.");
        var yearEnd = new DateOnly(c.FromYear, 12, 31);
        var nextYearStart = yearEnd.AddDays(1);
        var closing = await db.Query<LeaveLedgerEntry>().Where(l => l.Year == c.FromYear)
            .GroupBy(l => new { l.EmployeeId, l.LeaveTypeId }).Select(g => new { g.Key.EmployeeId, g.Key.LeaveTypeId, Balance = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var empIds = closing.Select(x => x.EmployeeId).Distinct().ToList();
        var employees = await db.Query<Employee>().Where(e => empIds.Contains(e.Id) && e.Status != EmploymentStatus.Terminated).ToDictionaryAsync(e => e.Id, ct);
        var count = 0;
        foreach (var row in closing.Where(r => r.Balance > 0 && employees.ContainsKey(r.EmployeeId)))
        {
            var policy = await balances.ResolvePolicyAsync(employees[row.EmployeeId], row.LeaveTypeId, yearEnd, ct);
            if (policy is null) continue;
            var carry = LeaveAccrualCalculator.CarryForward(policy, row.Balance);
            var expire = row.Balance - carry;
            if (expire > 0)
                await ledger.AddAsync(LeaveLedgerEntry.Create(tenantId, row.EmployeeId, row.LeaveTypeId, c.FromYear, yearEnd, LeaveLedgerEntryType.Expiry, -expire, key, "Year-end lapse"), ct);
            if (carry > 0)
            {
                DateOnly? expiresOn = policy.CarryForwardExpiryMonths > 0 ? nextYearStart.AddMonths(policy.CarryForwardExpiryMonths).AddDays(-1) : null;
                await ledger.AddAsync(LeaveLedgerEntry.Create(tenantId, row.EmployeeId, row.LeaveTypeId, c.FromYear + 1, nextYearStart, LeaveLedgerEntryType.CarryForward, carry, key, $"Carried forward from {c.FromYear}", expiresOn), ct);
            }
            count++;
        }
        return count;
    }
}

/// <summary>Expires carried-forward days whose validity has ended (unused portion only).</summary>
[RequirePermission(Permissions.Leave.AccrualRun)]
public sealed record ExpireCarryForwardCommand(DateOnly AsOf) : ICommand<int>;
internal sealed class ExpireCarryForwardHandler(IReadStore db, IRepository<LeaveLedgerEntry> ledger, ITenantContext tenant) : IRequestHandler<ExpireCarryForwardCommand, int>
{
    public async Task<int> Handle(ExpireCarryForwardCommand c, CancellationToken ct)
    {
        var tenantId = tenant.RequireTenantId();
        var due = await db.Query<LeaveLedgerEntry>().Where(l => l.EntryType == LeaveLedgerEntryType.CarryForward && l.ExpiresOn != null && l.ExpiresOn < c.AsOf).ToListAsync(ct);
        var count = 0;
        foreach (var cf in due)
        {
            var key = RunLeaveAccrualHandler.DeterministicGuid($"cfexpire:{cf.Id}");
            if (await db.Query<LeaveLedgerEntry>().AnyAsync(l => l.ReferenceId == key, ct)) continue;
            var takenSinceYearStart = -await db.Query<LeaveLedgerEntry>().Where(l => l.EmployeeId == cf.EmployeeId && l.LeaveTypeId == cf.LeaveTypeId && l.Year == cf.Year
                && (l.EntryType == LeaveLedgerEntryType.Taken || l.EntryType == LeaveLedgerEntryType.Reversal || l.EntryType == LeaveLedgerEntryType.Encashment) && l.EntryDate <= cf.ExpiresOn).SumAsync(l => l.Amount, ct);
            var unused = Math.Max(0, cf.Amount - takenSinceYearStart);
            if (unused <= 0) continue;
            await ledger.AddAsync(LeaveLedgerEntry.Create(tenantId, cf.EmployeeId, cf.LeaveTypeId, cf.Year, cf.ExpiresOn!.Value, LeaveLedgerEntryType.Expiry, -unused, key, "Carry-forward expired"), ct);
            count++;
        }
        return count;
    }
}

/// <summary>Encash leave days: debits the ledger and creates a payroll adjustment for the period.</summary>
[RequirePermission(Permissions.Leave.BalanceAdjust), RequireModule(Modules.Leave)]
public sealed record EncashLeaveCommand(Guid EmployeeId, Guid LeaveTypeId, decimal Days, int PayYear, int PayMonth) : ICommand<decimal>;
internal sealed class EncashLeaveHandler(IReadStore db, IRepository<LeaveLedgerEntry> ledger, IRepository<Domain.Payroll.PayrollAdjustment> adjustments, ILeaveBalanceService balances,
    ITenantContext tenant, IClock clock, ISettingsProvider<PayrollSettings> payrollSettings) : IRequestHandler<EncashLeaveCommand, decimal>
{
    public async Task<decimal> Handle(EncashLeaveCommand c, CancellationToken ct)
    {
        if (c.Days <= 0) throw new DomainException("Days must be positive.");
        var employee = await db.Query<Employee>().Include(e => e.SalaryHistory).ThenInclude(s => s.Components).FirstOrDefaultAsync(e => e.Id == c.EmployeeId, ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var today = clock.TodayIn("UTC");
        var policy = await balances.ResolvePolicyAsync(employee, c.LeaveTypeId, today, ct);
        if (policy is null || !policy.EncashmentAllowed) throw new DomainException("Encashment is not allowed for this leave type.", "encash_not_allowed");
        var encashedThisYear = -await db.Query<LeaveLedgerEntry>().Where(l => l.EmployeeId == c.EmployeeId && l.LeaveTypeId == c.LeaveTypeId && l.Year == today.Year && l.EntryType == LeaveLedgerEntryType.Encashment).SumAsync(l => l.Amount, ct);
        if (encashedThisYear + c.Days > policy.MaxEncashmentDaysPerYear) throw new DomainException($"Maximum {policy.MaxEncashmentDaysPerYear} days can be encashed per year.", "encash_limit");
        var available = await balances.GetAvailableAsync(c.EmployeeId, c.LeaveTypeId, today.Year, null, ct);
        if (available < c.Days) throw new DomainException("Insufficient balance to encash.", "insufficient_balance");
        var salary = employee.CurrentSalary(today) ?? throw new DomainException("Employee has no active salary.");
        var cfg = await payrollSettings.GetAsync(new SettingContext(employee.CountryCode, employee.LegalEntityId), ct);
        var dailyRate = salary.AmountOf(cfg.OvertimeBaseComponent) * 12m / 365m;
        var amount = Math.Round(dailyRate * c.Days, 2, MidpointRounding.AwayFromZero);
        var tenantId = tenant.RequireTenantId();
        await ledger.AddAsync(LeaveLedgerEntry.Create(tenantId, c.EmployeeId, c.LeaveTypeId, today.Year, today, LeaveLedgerEntryType.Encashment, -c.Days, null, $"Encashed {c.Days} day(s)"), ct);
        await adjustments.AddAsync(Domain.Payroll.PayrollAdjustment.Create(tenantId, c.EmployeeId, c.PayYear, c.PayMonth, "LEAVE_ENCASH", amount, $"Leave encashment {c.Days} day(s)"), ct);
        return amount;
    }
}
