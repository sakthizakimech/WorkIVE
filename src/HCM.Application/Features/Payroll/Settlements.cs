using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

// ======================= Gratuity advance =======================
public sealed record GratuityAdvanceResultDto(Guid AdjustmentId, decimal Accrued, decimal AlreadyPaid, decimal Remaining);

/// <summary>
/// Pays part of the accrued gratuity before the employee leaves: a non-taxable GRATUITY_ADV earning in the given month's payroll, recorded
/// against the employee's gratuity so the final award is reduced by it. The advance cannot exceed the award accrued at the end of that month.
/// </summary>
[RequirePermission(Permissions.Payroll.SettlementManage), RequireModule(Modules.Payroll)]
public sealed record PayGratuityAdvanceCommand(Guid EmployeeId, int Year, int Month, decimal Amount, string Reason) : ICommand<GratuityAdvanceResultDto>;

public sealed class PayGratuityAdvanceValidator : AbstractValidator<PayGratuityAdvanceCommand>
{
    public PayGratuityAdvanceValidator()
    {
        RuleFor(x => x.Month).InclusiveBetween(1, 12);
        RuleFor(x => x.Year).InclusiveBetween(2000, 2100);
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

internal sealed class PayGratuityAdvanceHandler(IRepository<PayrollAdjustment> adjustments, IRepository<PayComponent> components, IRepository<GratuityOpening> openings,
    IReadStore db, IAccessService access, IPayrollCalculator calculator, ITenantContext tenant) : IRequestHandler<PayGratuityAdvanceCommand, GratuityAdvanceResultDto>
{
    public const string Code = "GRATUITY_ADV";

    public async Task<GratuityAdvanceResultDto> Handle(PayGratuityAdvanceCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Payroll.SettlementManage, ct);
        var e = await db.Query<Employee>().Include(x => x.SalaryHistory).ThenInclude(s => s.Components).Include(x => x.Contracts)
            .FirstOrDefaultAsync(x => x.Id == c.EmployeeId, ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (e.Status == EmploymentStatus.Terminated) throw new DomainException("The employee has left; settle gratuity in the final settlement.", "employee_terminated");
        await CreatePayrollAdjustmentHandler.EnsurePeriodOpenAsync(db, e.Id, c.Year, c.Month, ct);

        // The accrued award (as if the employer ended employment at month end) is already net of earlier advances.
        var end = new DateOnly(c.Year, c.Month, DateTime.DaysInMonth(c.Year, c.Month));
        var accrued = await calculator.EndOfServiceAsync(e, end, TerminationType.Termination, ct);
        if (c.Amount > accrued.Amount)
            throw new DomainException($"The advance exceeds the gratuity accrued at {end:yyyy-MM-dd} ({accrued.Amount:N2}).", "advance_exceeds_accrued");

        if (!await components.AnyAsync(p => p.Code == Code, ct))
        {
            var comp = PayComponent.Create(tenant.RequireTenantId(), Code, LocalizedText.Of("Gratuity advance", "سلفة مكافأة نهاية الخدمة"), PayComponentType.Earning,
                CalculationMethod.Input, calcOrder: 820, payslipOrder: 820);
            comp.Configure(taxable: false, recurring: false, prorated: false, gratuity: false, socialSecurity: false, showOnPayslip: true, RoundingRule.Nearest, 2, null, null);
            await components.AddAsync(comp, ct);
        }
        var adjustment = PayrollAdjustment.Create(tenant.RequireTenantId(), e.Id, c.Year, c.Month, Code, c.Amount, c.Reason);
        await adjustments.AddAsync(adjustment, ct);
        var opening = await SaveGratuityOpeningHandler.Upsert(openings, tenant.RequireTenantId(), e.Id, ct, o =>
        {
            if (o.AsOfDate == default) o.Set(end, 0, 0, null, "Gratuity advances");
            o.AddPaid(c.Amount);
        });
        return new GratuityAdvanceResultDto(adjustment.Id, accrued.Amount, opening.AlreadyPaid, accrued.Amount - c.Amount);
    }
}

// ======================= Final settlement statement =======================
/// <summary>A leaver's final settlement as a PDF: service details, every earning and deduction with its basis, and the net payable.</summary>
[RequirePermission(Permissions.Payroll.View, Permissions.Payroll.SettlementManage), RequireModule(Modules.Payroll)]
public sealed record GetSettlementStatementPdfQuery(Guid RunId, Guid EmployeeId) : IQuery<FileDto>, IPayrollRunRequest;

internal sealed class GetSettlementStatementPdfHandler(IReadStore db, IAccessService access, IPdfGenerator pdf, ITenantContext tenant, ICurrentUser user)
    : IRequestHandler<GetSettlementStatementPdfQuery, FileDto>
{
    public async Task<FileDto> Handle(GetSettlementStatementPdfQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Payroll.View, ct);
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.RunId, ct) ?? throw new NotFoundException("PayrollRun", q.RunId);
        if (run.RunType != PayrollRunType.FinalSettlement) throw new DomainException("This is not a final settlement run.", "not_final_settlement");
        var slip = await db.Query<Payslip>().Include(p => p.Lines).FirstOrDefaultAsync(p => p.PayrollRunId == run.Id && p.EmployeeId == q.EmployeeId, ct)
                   ?? throw new NotFoundException("Payslip", q.EmployeeId);
        var e = await db.Query<Employee>().FirstAsync(x => x.Id == q.EmployeeId, ct);
        var le = await db.Query<LegalEntity>().FirstAsync(l => l.Id == run.LegalEntityId, ct);
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == tenant.RequireTenantId(), ct);
        var rtl = user.Culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
        string Money(decimal v) => $"{v:N2} {slip.Currency}";

        var rows = new List<IReadOnlyList<string>>();
        void Section(string title, PayComponentType type, string totalLabel, decimal total)
        {
            var lines = slip.Lines.Where(l => l.Type == type).OrderBy(l => l.Order).ToList();
            if (lines.Count == 0) return;
            rows.Add([title, "", ""]);
            foreach (var l in lines) rows.Add([$"   {l.ComponentName}", l.Note ?? "", Money(l.Amount)]);
            rows.Add([totalLabel, "", Money(total)]);
        }
        Section("Earnings", PayComponentType.Earning, "Total earnings", slip.GrossEarnings);
        Section("Deductions", PayComponentType.Deduction, "Total deductions", slip.TotalDeductions);
        rows.Add(["Net amount payable", slip.IsOnHold ? "On hold" : "", Money(slip.NetPay)]);
        var advances = await db.Query<GratuityOpening>().Where(o => o.EmployeeId == e.Id).Select(o => o.AlreadyPaid).FirstOrDefaultAsync(ct);
        if (advances > 0) rows.Add(["Gratuity paid before leaving", "Deducted from the end-of-service award above", Money(advances)]);

        var years = e.LastWorkingDate is { } lwd ? Math.Round((lwd.DayNumber - e.HireDate.DayNumber + 1) / 365m, 2) : 0;
        var subtitle = $"{e.DisplayName} ({e.EmployeeNumber}) · {e.JobTitle} · Joined {e.HireDate:dd MMM yyyy} · Last working day {e.LastWorkingDate:dd MMM yyyy} · " +
                       $"{e.TerminationType} · Service {years:0.##} years · Paid {run.PayDate:dd MMM yyyy}";
        var bytes = pdf.RenderTable("Final settlement statement", ["Item", "Basis", "Amount"], rows, subtitle, t.Branding.PrimaryColor, le.Name, rtl);
        return new FileDto(bytes, "application/pdf", $"final-settlement-{e.EmployeeNumber}.pdf");
    }
}
