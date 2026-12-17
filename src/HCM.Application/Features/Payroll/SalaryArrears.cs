using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

public sealed record ArrearsLineDto(int Year, int Month, DateOnly PeriodStart, DateOnly PeriodEnd, string ComponentCode, string ComponentName, decimal Paid, decimal Due, decimal Difference);
public sealed record ArrearsPreviewDto(Guid EmployeeId, string EmployeeName, string Currency, IReadOnlyList<ArrearsLineDto> Lines, decimal Total);

/// <summary>
/// Back pay after a backdated salary change: for each month already paid (locked or published regular payroll), what the salary history now says
/// was due for each salary component, less what the payslip paid and less arrears already raised for that month.
/// </summary>
public sealed class ArrearsCalculator(IReadStore db, IClock clock)
{
    public const int LookbackMonths = 12;

    public async Task<ArrearsPreviewDto> PreviewAsync(Guid employeeId, CancellationToken ct)
    {
        var e = await db.Query<Employee>().Include(x => x.SalaryHistory).ThenInclude(s => s.Components)
                    .FirstOrDefaultAsync(x => x.Id == employeeId, ct) ?? throw new NotFoundException("Employee", employeeId);
        var country = await db.Query<LegalEntity>().Where(l => l.Id == e.LegalEntityId).Select(l => l.CountryCode).FirstAsync(ct);
        var components = (await db.Query<PayComponent>().Where(c => c.IsActive && c.Type == PayComponentType.Earning).ToListAsync(ct))
            .Where(c => c.CountryCode is null || c.CountryCode == country)
            .Where(c => c.Method is CalculationMethod.Fixed or CalculationMethod.Input or CalculationMethod.PercentOfComponent)
            .OrderBy(c => c.CalculationOrder).ToList();
        var salaryCodes = e.SalaryHistory.SelectMany(s => s.Components).Select(c => c.ComponentCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currency = e.SalaryHistory.OrderByDescending(s => s.EffectiveFrom).Select(s => s.Currency).FirstOrDefault() ?? "";

        var oldest = DateOnly.FromDateTime(clock.UtcNow).AddMonths(-LookbackMonths);
        var paid = await (from p in db.Query<Payslip>().Include(p => p.Lines)
                          join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                          where p.EmployeeId == employeeId && !p.IsOnHold && r.RunType == PayrollRunType.Regular && r.PeriodStart >= oldest
                                && (r.RunStatus == PayrollRunStatus.Locked || r.RunStatus == PayrollRunStatus.Published)
                          orderby r.PeriodStart
                          select new { Slip = p, r.Year, r.Month, r.PeriodStart, r.PeriodEnd }).ToListAsync(ct);
        // Retro adjustments: those covering a month count as paid for it; those paid out in a run are not that run's own salary.
        var raised = await db.Query<PayrollAdjustment>().Where(a => a.EmployeeId == employeeId && a.IsRetro).ToListAsync(ct);

        var lines = new List<ArrearsLineDto>();
        foreach (var m in paid)
        {
            var periodDays = m.PeriodEnd.DayNumber - m.PeriodStart.DayNumber + 1;
            var segments = e.SalaryHistory.Where(s => s.EffectiveFrom <= m.PeriodEnd && (s.EffectiveTo == null || s.EffectiveTo >= m.PeriodStart)).OrderBy(s => s.EffectiveFrom).ToList();
            if (segments.Count == 0) continue;
            var monthly = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var seg in segments)
            {
                var from = seg.EffectiveFrom > m.PeriodStart ? seg.EffectiveFrom : m.PeriodStart;
                var to = seg.EffectiveTo is { } end && end < m.PeriodEnd ? end : m.PeriodEnd;
                var weight = segments.Count == 1 ? 1 : (decimal)(to.DayNumber - from.DayNumber + 1) / periodDays;
                foreach (var c in seg.Components) monthly[c.ComponentCode] = monthly.GetValueOrDefault(c.ComponentCode) + c.Amount * weight;
            }
            var fraction = m.Slip.WorkingDays == 0 ? 1 : m.Slip.PaidDays / m.Slip.WorkingDays;
            var due = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var comp in components)
            {
                decimal amount;
                if (comp.Method == CalculationMethod.PercentOfComponent)
                {
                    if (comp.BaseComponentCode is null || !due.TryGetValue(comp.BaseComponentCode, out var b)) continue;
                    amount = b * (comp.Percentage ?? 0) / 100m;
                }
                else
                {
                    if (!monthly.TryGetValue(comp.Code, out var v)) continue;
                    amount = comp.IsProrated ? v * fraction : v;
                }
                due[comp.Code] = comp.ApplyRounding(amount);
            }
            foreach (var comp in components.Where(c => due.ContainsKey(c.Code) || salaryCodes.Contains(c.Code)))
            {
                var dueAmount = due.GetValueOrDefault(comp.Code);
                var paidAmount = m.Slip.Lines.Where(l => l.ComponentCode == comp.Code).Sum(l => l.Amount)
                                 - raised.Where(a => a.ProcessedInRunId == m.Slip.PayrollRunId && a.ComponentCode == comp.Code).Sum(a => a.Amount);
                var already = raised.Where(a => a.ComponentCode == comp.Code && a.RetroFrom == m.PeriodStart && a.RetroTo == m.PeriodEnd).Sum(a => a.Amount);
                var diff = Math.Round(dueAmount - paidAmount - already, 2);
                if (Math.Abs(diff) >= 0.01m)
                    lines.Add(new(m.Year, m.Month, m.PeriodStart, m.PeriodEnd, comp.Code, comp.Name.Resolve("en"), paidAmount + already, dueAmount, diff));
            }
        }
        return new(e.Id, e.DisplayName, currency, lines, lines.Sum(l => l.Difference));
    }
}

[RequirePermission(Permissions.Payroll.AdjustmentManage), RequireModule(Modules.Payroll)]
public sealed record GetSalaryArrearsQuery(Guid EmployeeId) : IQuery<ArrearsPreviewDto>;

internal sealed class GetSalaryArrearsHandler(ArrearsCalculator calculator, IAccessService access) : IRequestHandler<GetSalaryArrearsQuery, ArrearsPreviewDto>
{
    public async Task<ArrearsPreviewDto> Handle(GetSalaryArrearsQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Payroll.AdjustmentManage, ct);
        return await calculator.PreviewAsync(q.EmployeeId, ct);
    }
}

/// <summary>Raises the arrears as retro adjustments (one per month and component) to be paid in the given open payroll month.</summary>
[RequirePermission(Permissions.Payroll.AdjustmentManage), RequireModule(Modules.Payroll)]
public sealed record CreateSalaryArrearsCommand(Guid EmployeeId, int Year, int Month) : ICommand<int>;

public sealed class CreateSalaryArrearsValidator : AbstractValidator<CreateSalaryArrearsCommand>
{
    public CreateSalaryArrearsValidator() => RuleFor(x => x.Month).InclusiveBetween(1, 12);
}

internal sealed class CreateSalaryArrearsHandler(ArrearsCalculator calculator, IRepository<PayrollAdjustment> repo, IReadStore db, IAccessService access, ITenantContext tenant)
    : IRequestHandler<CreateSalaryArrearsCommand, int>
{
    public async Task<int> Handle(CreateSalaryArrearsCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Payroll.AdjustmentManage, ct);
        await CreatePayrollAdjustmentHandler.EnsurePeriodOpenAsync(db, c.EmployeeId, c.Year, c.Month, ct);
        var preview = await calculator.PreviewAsync(c.EmployeeId, ct);
        if (preview.Lines.Count == 0) throw new DomainException("No arrears are due: paid months match the salary history.", "no_arrears");
        if (preview.Lines.Any(l => new DateOnly(c.Year, c.Month, 1) <= l.PeriodStart))
            throw new DomainException("Pay arrears in a month after the months they cover.", "arrears_period");
        foreach (var l in preview.Lines)
            await repo.AddAsync(PayrollAdjustment.Create(tenant.RequireTenantId(), c.EmployeeId, c.Year, c.Month, l.ComponentCode, l.Difference,
                $"Salary arrears for {l.PeriodStart:MMM yyyy}", true, l.PeriodStart, l.PeriodEnd), ct);
        return preview.Lines.Count;
    }
}
