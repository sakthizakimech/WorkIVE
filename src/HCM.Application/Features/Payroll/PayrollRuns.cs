using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Workflow;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Domain.Workflow;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

public sealed record PayrollRunDto(Guid Id, Guid LegalEntityId, string LegalEntityName, int Year, int Month, PayrollRunType RunType, DateOnly PeriodStart, DateOnly PeriodEnd,
    DateOnly PayDate, string Currency, PayrollRunStatus RunStatus, WorkflowStatus ApprovalStatus, Guid? WorkflowInstanceId, int EmployeeCount, decimal TotalGross,
    decimal TotalDeductions, decimal TotalNet, decimal TotalEmployerCost, DateTime? CalculatedAt, DateTime? ApprovedAt, DateTime? LockedAt, DateTime? PublishedAt, string? Notes);

public sealed record PayslipSummaryDto(Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, Guid? DepartmentId, decimal PaidDays, decimal LopDays,
    decimal OvertimeHours, decimal GrossEarnings, decimal TotalDeductions, decimal NetPay, bool IsOnHold, string? Warnings);

public sealed record PayslipLineDto(string Code, string Name, PayComponentType Type, decimal Amount, string? Note);

public sealed record PayslipDto(Guid Id, Guid PayrollRunId, int Year, int Month, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly PayDate, Guid EmployeeId, string EmployeeNumber,
    string EmployeeName, string Currency, decimal WorkingDays, decimal PaidDays, decimal LopDays, decimal OvertimeHours, decimal GrossEarnings, decimal TotalDeductions,
    decimal EmployerContributions, decimal NetPay, string? BankName, string? BankAccountMasked, IReadOnlyList<PayslipLineDto> Lines, string? Warnings);

public sealed record PayrollVarianceDto(Guid EmployeeId, string EmployeeNumber, string EmployeeName, decimal PreviousNet, decimal CurrentNet, decimal Difference, decimal PercentChange);

internal sealed class PayrollRunWithPayslipsSpec : Specification<PayrollRun>
{
    public PayrollRunWithPayslipsSpec(Guid id)
    {
        Where(r => r.Id == id);
        Include("Payslips.Lines");
    }
}

internal static class PayrollMapping
{
    public static PayrollRunDto ToDto(this PayrollRun r, string legalEntityName) => new(r.Id, r.LegalEntityId, legalEntityName, r.Year, r.Month, r.RunType, r.PeriodStart, r.PeriodEnd,
        r.PayDate, r.Currency, r.RunStatus, r.Status, r.WorkflowInstanceId, r.EmployeeCount, r.TotalGross, r.TotalDeductions, r.TotalNet, r.TotalEmployerCost,
        r.CalculatedAt, r.ApprovedAt, r.LockedAt, r.PublishedAt, r.Notes);

    public static string MaskAccount(string? plain) => string.IsNullOrEmpty(plain) ? "" : plain.Length <= 4 ? "****" : new string('*', plain.Length - 4) + plain[^4..];

    public static string SafeDecrypt(this IFieldEncryptor encryptor, string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        try { return encryptor.Decrypt(value); }
        catch (FormatException) { return value; }
        catch (System.Security.Cryptography.CryptographicException) { return value; }
    }
}

// ---------- Queries ----------

[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record ListPayrollRunsQuery(Guid? LegalEntityId, int? Year, PayrollRunStatus? Status) : IQuery<IReadOnlyList<PayrollRunDto>>;

internal sealed class ListPayrollRunsHandler(IReadStore db, IAccessService access) : IRequestHandler<ListPayrollRunsQuery, IReadOnlyList<PayrollRunDto>>
{
    public async Task<IReadOnlyList<PayrollRunDto>> Handle(ListPayrollRunsQuery q, CancellationToken ct)
    {
        var runs = db.Query<PayrollRun>();
        // Only runs of legal entities the user's payroll access reaches.
        if (await access.LegalEntityScopeAsync([Permissions.Payroll.View], ct) is { } allowed) runs = runs.Where(r => allowed.Contains(r.LegalEntityId));
        if (q.LegalEntityId is not null) runs = runs.Where(r => r.LegalEntityId == q.LegalEntityId);
        if (q.Year is not null) runs = runs.Where(r => r.Year == q.Year);
        if (q.Status is not null) runs = runs.Where(r => r.RunStatus == q.Status);
        var list = await runs.OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).ThenByDescending(r => r.CreatedAt).Take(200).ToListAsync(ct);
        var names = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return list.Select(r => r.ToDto(names.GetValueOrDefault(r.LegalEntityId, ""))).ToList();
    }
}

[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record GetPayrollRunQuery(Guid Id) : IQuery<PayrollRunDto>, IPayrollRunRequest
{
    Guid IPayrollRunRequest.RunId => Id;
}

internal sealed class GetPayrollRunHandler(IReadStore db) : IRequestHandler<GetPayrollRunQuery, PayrollRunDto>
{
    public async Task<PayrollRunDto> Handle(GetPayrollRunQuery q, CancellationToken ct)
    {
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.Id, ct) ?? throw new NotFoundException("PayrollRun", q.Id);
        var le = await db.Query<LegalEntity>().Where(l => l.Id == run.LegalEntityId).Select(l => l.Name).FirstOrDefaultAsync(ct);
        return run.ToDto(le ?? "");
    }
}

[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record GetRunPayslipsQuery(Guid RunId, string? Search, bool? WithWarningsOnly, int Page = 1, int PageSize = 50) : IQuery<PagedResult<PayslipSummaryDto>>, IPayrollRunRequest;

internal sealed class GetRunPayslipsHandler(IReadStore db, IAccessService access) : IRequestHandler<GetRunPayslipsQuery, PagedResult<PayslipSummaryDto>>
{
    public async Task<PagedResult<PayslipSummaryDto>> Handle(GetRunPayslipsQuery q, CancellationToken ct)
    {
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.View, ct);
        var slips = db.Query<Payslip>().Where(p => p.PayrollRunId == q.RunId && scoped.Contains(p.EmployeeId));
        if (!string.IsNullOrWhiteSpace(q.Search)) slips = slips.Where(p => p.EmployeeName.Contains(q.Search) || p.EmployeeNumber.Contains(q.Search));
        if (q.WithWarningsOnly == true) slips = slips.Where(p => p.Warnings != null);
        var total = await slips.CountAsync(ct);
        var page = new PageRequest(q.Page, q.PageSize);
        var items = await slips.OrderBy(p => p.EmployeeNumber).Skip(page.Skip).Take(page.SafePageSize)
            .Select(p => new PayslipSummaryDto(p.Id, p.EmployeeId, p.EmployeeNumber, p.EmployeeName, p.DepartmentId, p.PaidDays, p.LopDays, p.OvertimeHours,
                p.GrossEarnings, p.TotalDeductions, p.NetPay, p.IsOnHold, p.Warnings)).ToListAsync(ct);
        return new PagedResult<PayslipSummaryDto>(items, total, page.SafePage, page.SafePageSize);
    }
}

/// <summary>Month-over-month net pay variance against the previous locked/published run of the same entity.</summary>
[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record GetPayrollVarianceQuery(Guid RunId, decimal ThresholdPercent = 10) : IQuery<IReadOnlyList<PayrollVarianceDto>>, IPayrollRunRequest;

internal sealed class GetPayrollVarianceHandler(IReadStore db) : IRequestHandler<GetPayrollVarianceQuery, IReadOnlyList<PayrollVarianceDto>>
{
    public async Task<IReadOnlyList<PayrollVarianceDto>> Handle(GetPayrollVarianceQuery q, CancellationToken ct)
    {
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.RunId, ct) ?? throw new NotFoundException("PayrollRun", q.RunId);
        var previous = await db.Query<PayrollRun>()
            .Where(r => r.LegalEntityId == run.LegalEntityId && r.RunType == PayrollRunType.Regular && r.PeriodEnd < run.PeriodStart
                        && (r.RunStatus == PayrollRunStatus.Locked || r.RunStatus == PayrollRunStatus.Published))
            .OrderByDescending(r => r.PeriodEnd).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
        var current = await db.Query<Payslip>().Where(p => p.PayrollRunId == run.Id).Select(p => new { p.EmployeeId, p.EmployeeNumber, p.EmployeeName, p.NetPay }).ToListAsync(ct);
        var prior = previous is null ? [] : await db.Query<Payslip>().Where(p => p.PayrollRunId == previous).ToDictionaryAsync(p => p.EmployeeId, p => p.NetPay, ct);
        return current.Select(c =>
            {
                var prev = prior.GetValueOrDefault(c.EmployeeId);
                var diff = c.NetPay - prev;
                var pct = prev == 0 ? (c.NetPay == 0 ? 0 : 100) : Math.Round(diff / prev * 100, 2);
                return new PayrollVarianceDto(c.EmployeeId, c.EmployeeNumber, c.EmployeeName, prev, c.NetPay, diff, pct);
            })
            .Where(v => Math.Abs(v.PercentChange) >= q.ThresholdPercent)
            .OrderByDescending(v => Math.Abs(v.PercentChange)).ToList();
    }
}

/// <summary>Payslip detail. Employees see their own published payslips; payroll users see any within scope.</summary>
[Authenticated, RequireModule(Modules.Payroll)]
public sealed record GetPayslipQuery(Guid PayslipId) : IQuery<PayslipDto>;

internal sealed class GetPayslipHandler(IReadStore db, ICurrentUser user, IAccessService access, IFieldEncryptor encryptor) : IRequestHandler<GetPayslipQuery, PayslipDto>
{
    public async Task<PayslipDto> Handle(GetPayslipQuery q, CancellationToken ct)
    {
        var slip = await db.Query<Payslip>().Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == q.PayslipId, ct) ?? throw new NotFoundException("Payslip", q.PayslipId);
        var run = await db.Query<PayrollRun>().FirstAsync(r => r.Id == slip.PayrollRunId, ct);
        await PayslipAccess.EnsureAsync(slip, run, user, access, ct);
        return PayslipAccess.ToDto(slip, run, encryptor);
    }
}

internal static class PayslipAccess
{
    public static async Task EnsureAsync(Payslip slip, PayrollRun run, ICurrentUser user, IAccessService access, CancellationToken ct)
    {
        var isOwn = user.EmployeeId == slip.EmployeeId;
        if (isOwn && run.RunStatus == PayrollRunStatus.Published && !slip.IsOnHold && await access.HasPermissionAsync(Permissions.Ess.PayslipView, ct)) return;
        await access.EnsureCanAccessEmployeeAsync(slip.EmployeeId, Permissions.Payroll.View, ct);
    }

    public static PayslipDto ToDto(Payslip p, PayrollRun r, IFieldEncryptor encryptor) => new(p.Id, r.Id, r.Year, r.Month, r.PeriodStart, r.PeriodEnd, r.PayDate, p.EmployeeId,
        p.EmployeeNumber, p.EmployeeName, p.Currency, p.WorkingDays, p.PaidDays, p.LopDays, p.OvertimeHours, p.GrossEarnings, p.TotalDeductions, p.EmployerContributions,
        p.NetPay, p.BankName, PayrollMapping.MaskAccount(encryptor.SafeDecrypt(p.BankAccount)),
        p.Lines.Select(l => new PayslipLineDto(l.ComponentCode, l.ComponentName, l.Type, l.Amount, l.Note)).ToList(), p.Warnings);
}

public sealed record MyPayslipDto(Guid Id, int Year, int Month, DateOnly PayDate, string Currency, decimal GrossEarnings, decimal TotalDeductions, decimal NetPay);

[RequirePermission(Permissions.Ess.PayslipView), RequireModule(Modules.Payroll)]
public sealed record GetMyPayslipsQuery(int? Year) : IQuery<IReadOnlyList<MyPayslipDto>>;

internal sealed class GetMyPayslipsHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyPayslipsQuery, IReadOnlyList<MyPayslipDto>>
{
    public async Task<IReadOnlyList<MyPayslipDto>> Handle(GetMyPayslipsQuery q, CancellationToken ct)
    {
        var employeeId = user.RequireEmployeeId();
        var query = from p in db.Query<Payslip>()
                    join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                    where p.EmployeeId == employeeId && r.RunStatus == PayrollRunStatus.Published && !p.IsOnHold
                    select new { p, r };
        if (q.Year is not null) query = query.Where(x => x.r.Year == q.Year);
        return await query.OrderByDescending(x => x.r.PayDate)
            .Select(x => new MyPayslipDto(x.p.Id, x.r.Year, x.r.Month, x.r.PayDate, x.p.Currency, x.p.GrossEarnings, x.p.TotalDeductions, x.p.NetPay)).ToListAsync(ct);
    }
}

[Authenticated, RequireModule(Modules.Payroll)]
public sealed record GetPayslipPdfQuery(Guid PayslipId) : IQuery<FileDto>;

internal sealed class GetPayslipPdfHandler(IReadStore db, ICurrentUser user, IAccessService access, IPdfGenerator pdf, ITenantContext tenant, IFieldEncryptor encryptor)
    : IRequestHandler<GetPayslipPdfQuery, FileDto>
{
    public async Task<FileDto> Handle(GetPayslipPdfQuery q, CancellationToken ct)
    {
        var slip = await db.Query<Payslip>().Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == q.PayslipId, ct) ?? throw new NotFoundException("Payslip", q.PayslipId);
        var run = await db.Query<PayrollRun>().FirstAsync(r => r.Id == slip.PayrollRunId, ct);
        await PayslipAccess.EnsureAsync(slip, run, user, access, ct);
        var model = await PayslipPdfBuilder.BuildAsync(db, tenant.RequireTenantId(), slip, run, user.Culture, encryptor, ct);
        return new FileDto(pdf.RenderPayslip(model), "application/pdf", $"payslip-{slip.EmployeeNumber}-{run.Year}-{run.Month:00}.pdf");
    }
}

internal static class PayslipPdfBuilder
{
    public static async Task<PayslipPdfModel> BuildAsync(IReadStore db, Guid tenantId, Payslip slip, PayrollRun run, string culture, IFieldEncryptor encryptor, CancellationToken ct)
    {
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == tenantId, ct);
        var le = await db.Query<LegalEntity>().FirstAsync(l => l.Id == run.LegalEntityId, ct);
        var emp = await db.Query<Employee>().Where(e => e.Id == slip.EmployeeId).Select(e => new { e.JobTitle, e.DepartmentId }).FirstOrDefaultAsync(ct);
        var dept = emp is null ? null : await db.Query<Department>().Where(d => d.Id == emp.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var rtl = culture.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
        List<(string, decimal)> Of(PayComponentType type) => slip.Lines.Where(l => l.Type == type).Select(l => (l.ComponentName, l.Amount)).ToList();
        var period = new DateTime(run.Year, run.Month, 1).ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo(rtl ? "ar-AE" : "en-US"));
        return new PayslipPdfModel(le.Name, le.Address?.Format(), t.Branding.LogoUrl, t.Branding.PrimaryColor, period, slip.EmployeeName, slip.EmployeeNumber,
            dept, emp?.JobTitle, PayrollMapping.MaskAccount(encryptor.SafeDecrypt(slip.BankAccount)), slip.Currency, slip.WorkingDays, slip.PaidDays, slip.LopDays,
            Of(PayComponentType.Earning), Of(PayComponentType.Deduction), Of(PayComponentType.EmployerContribution),
            slip.GrossEarnings, slip.TotalDeductions, slip.NetPay, rtl);
    }
}

// ---------- Commands ----------

[RequirePermission(Permissions.Payroll.Run), RequireModule(Modules.Payroll)]
public sealed record CreatePayrollRunCommand(Guid LegalEntityId, int Year, int Month, PayrollRunType RunType, DateOnly? PayDate, DateOnly? PeriodStart, DateOnly? PeriodEnd, string? Notes)
    : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class CreatePayrollRunValidator : AbstractValidator<CreatePayrollRunCommand>
{
    public CreatePayrollRunValidator()
    {
        RuleFor(x => x.Year).InclusiveBetween(2000, 2100);
        RuleFor(x => x.Month).InclusiveBetween(1, 12);
        RuleFor(x => x).Must(x => x.PeriodStart is null == x.PeriodEnd is null).WithMessage("Provide both period start and end, or neither.");
    }
}

internal sealed class CreatePayrollRunHandler(IRepository<PayrollRun> runs, IReadStore db, ITenantContext tenant, ISettingsResolver settings)
    : IRequestHandler<CreatePayrollRunCommand, Guid>
{
    public async Task<Guid> Handle(CreatePayrollRunCommand c, CancellationToken ct)
    {
        var le = await db.Query<LegalEntity>().FirstOrDefaultAsync(l => l.Id == c.LegalEntityId, ct) ?? throw new NotFoundException("LegalEntity", c.LegalEntityId);
        if (c.RunType == PayrollRunType.Regular && await db.Query<PayrollRun>().AnyAsync(r => r.LegalEntityId == c.LegalEntityId && r.Year == c.Year && r.Month == c.Month
                && r.RunType == PayrollRunType.Regular && r.RunStatus != PayrollRunStatus.Cancelled, ct))
            throw new ConflictException($"A regular payroll run already exists for {le.Name} {c.Year}-{c.Month:00}.");
        var cfg = await settings.GetAsync<PayrollSettings>("payroll.general", new SettingContext(le.CountryCode, le.Id), ct);
        var monthEnd = new DateOnly(c.Year, c.Month, 1).AddMonths(1).AddDays(-1);
        var payDate = c.PayDate ?? new DateOnly(c.Year, c.Month, Math.Min(cfg.PayDay, monthEnd.Day));
        var run = PayrollRun.Create(tenant.RequireTenantId(), le.Id, c.Year, c.Month, le.BaseCurrency, payDate, c.RunType, c.PeriodStart, c.PeriodEnd);
        await runs.AddAsync(run, ct);
        return run.Id;
    }
}

/// <summary>Calculates (or recalculates) the run. Optionally limited to specific employees (off-cycle / final settlement).</summary>
[RequirePermission(Permissions.Payroll.Run), RequireModule(Modules.Payroll)]
public sealed record CalculatePayrollRunCommand(Guid RunId, IReadOnlyCollection<Guid>? EmployeeIds) : ICommand<PayrollRunDto>, IPayrollRunRequest;

internal sealed class CalculatePayrollRunHandler(IRepository<PayrollRun> runs, IPayrollCalculator calculator, IClock clock, IReadStore db)
    : IRequestHandler<CalculatePayrollRunCommand, PayrollRunDto>
{
    public async Task<PayrollRunDto> Handle(CalculatePayrollRunCommand c, CancellationToken ct)
    {
        var run = await runs.FirstOrDefaultAsync(new PayrollRunWithPayslipsSpec(c.RunId), ct) ?? throw new NotFoundException("PayrollRun", c.RunId);
        if (run.RunType is PayrollRunType.FinalSettlement or PayrollRunType.OffCycle && c.EmployeeIds is not { Count: > 0 })
            throw new DomainException("Select the employees for an off-cycle or final settlement run.", "employees_required");
        var results = await calculator.CalculateAsync(run, c.EmployeeIds, ct);
        run.SetResults(results, clock.UtcNow);
        var le = await db.Query<LegalEntity>().Where(l => l.Id == run.LegalEntityId).Select(l => l.Name).FirstAsync(ct);
        return run.ToDto(le);
    }
}

[RequirePermission(Permissions.Payroll.Run), RequireModule(Modules.Payroll)]
public sealed record HoldPayslipCommand(Guid RunId, Guid EmployeeId, bool Hold) : ICommand, IPayrollRunRequest;

internal sealed class HoldPayslipHandler(IRepository<PayrollRun> runs) : IRequestHandler<HoldPayslipCommand>
{
    public async Task Handle(HoldPayslipCommand c, CancellationToken ct)
    {
        var run = await runs.FirstOrDefaultAsync(new PayrollRunWithPayslipsSpec(c.RunId), ct) ?? throw new NotFoundException("PayrollRun", c.RunId);
        run.HoldPayslip(c.EmployeeId, c.Hold);
    }
}

/// <summary>Submits the calculated run into the approval workflow (or approves directly when no workflow is configured).</summary>
[RequirePermission(Permissions.Payroll.Run), RequireModule(Modules.Payroll)]
public sealed record SubmitPayrollRunCommand(Guid RunId, string? Notes) : ICommand, IPayrollRunRequest;

internal sealed class SubmitPayrollRunHandler(IRepository<PayrollRun> runs, IWorkflowEngine workflow, IReadStore db) : IRequestHandler<SubmitPayrollRunCommand>
{
    public async Task Handle(SubmitPayrollRunCommand c, CancellationToken ct)
    {
        var run = await runs.FirstOrDefaultAsync(new PayrollRunWithPayslipsSpec(c.RunId), ct) ?? throw new NotFoundException("PayrollRun", c.RunId);
        if (run.Payslips.Any(p => !p.IsOnHold && p.NetPay < 0))
            throw new DomainException("Resolve or hold payslips with negative net pay before submitting.", "negative_net");
        run.SubmitForReview(c.Notes);
        var le = await db.Query<LegalEntity>().Where(l => l.Id == run.LegalEntityId).Select(l => l.Name).FirstAsync(ct);
        await workflow.SubmitAsync(run, $"Payroll {le} {run.Year}-{run.Month:00}", $"{run.EmployeeCount} employees · net {run.TotalNet:N2} {run.Currency}", null, ct, run.LegalEntityId);
    }
}

[RequirePermission(Permissions.Payroll.Run), RequireModule(Modules.Payroll)]
public sealed record ReopenPayrollRunCommand(Guid RunId, string Reason) : ICommand, IPayrollRunRequest;

internal sealed class ReopenPayrollRunHandler(IRepository<PayrollRun> runs, IRepository<WorkflowInstance> instances, ICurrentUser user, IClock clock) : IRequestHandler<ReopenPayrollRunCommand>
{
    public async Task Handle(ReopenPayrollRunCommand c, CancellationToken ct)
    {
        var run = await runs.GetRequiredAsync(c.RunId, ct);
        if (run.WorkflowInstanceId is { } wfId && run.RunStatus == PayrollRunStatus.InReview)
        {
            var instance = await instances.FirstOrDefaultAsync(new AdHocSpecification<WorkflowInstance>(i => i.Id == wfId, false, "Tasks"), ct);
            if (instance is { IsOpen: true })
            {
                // Cancelling the instance moves the run back to Calculated via the subject callback.
                instance.Cancel(user.RequireUserId(), user.UserName, $"Payroll reopened: {c.Reason}", run, clock.UtcNow, isAdmin: true);
                return;
            }
        }
        run.Reopen();
    }
}

[RequirePermission(Permissions.Payroll.Run), RequireModule(Modules.Payroll)]
public sealed record CancelPayrollRunCommand(Guid RunId) : ICommand, IPayrollRunRequest;

internal sealed class CancelPayrollRunHandler(IRepository<PayrollRun> runs) : IRequestHandler<CancelPayrollRunCommand>
{
    public async Task Handle(CancelPayrollRunCommand c, CancellationToken ct) => (await runs.GetRequiredAsync(c.RunId, ct)).Cancel();
}

/// <summary>Locks an approved run: records loan installments, marks adjustments processed, final-settlement flags; attendance locks via event.</summary>
[RequirePermission(Permissions.Payroll.Lock), RequireModule(Modules.Payroll)]
public sealed record LockPayrollRunCommand(Guid RunId) : ICommand, IPayrollRunRequest;

internal sealed class LockPayrollRunHandler(IRepository<PayrollRun> runs, IRepository<Loan> loans, IRepository<PayrollAdjustment> adjustments, IRepository<Employee> employees, IClock clock,
    Leave.ILeaveBalanceService balances, IRepository<Domain.Leave.LeaveLedgerEntry> ledger)
    : IRequestHandler<LockPayrollRunCommand>
{
    public async Task Handle(LockPayrollRunCommand c, CancellationToken ct)
    {
        var run = await runs.FirstOrDefaultAsync(new PayrollRunWithPayslipsSpec(c.RunId), ct) ?? throw new NotFoundException("PayrollRun", c.RunId);
        run.Lock(clock.UtcNow);
        var paid = run.Payslips.Where(p => !p.IsOnHold).ToList();
        var paidIds = paid.Select(p => p.EmployeeId).ToList();

        var activeLoans = await loans.ListAsync(new AdHocSpecification<Loan>(l => paidIds.Contains(l.EmployeeId) && l.LoanStatus == LoanStatus.Active, false, "Repayments"), ct);
        foreach (var slip in paid)
        {
            var loanDeduction = slip.Lines.Where(l => l.ComponentCode == "LOAN").Sum(l => l.Amount);
            foreach (var loan in activeLoans.Where(l => l.EmployeeId == slip.EmployeeId).OrderBy(l => l.CreatedAt))
            {
                if (loanDeduction <= 0) break;
                var due = loan.InstallmentDue(run.Year, run.Month);
                var amount = Math.Min(due, loanDeduction);
                if (amount <= 0) continue;
                loan.RecordRepayment(run.Year, run.Month, amount, run.Id);
                loanDeduction -= amount;
            }
        }

        var adj = await adjustments.ListAsync(new AdHocSpecification<PayrollAdjustment>(a => paidIds.Contains(a.EmployeeId) && a.Year == run.Year && a.Month == run.Month && a.ProcessedInRunId == null), ct);
        foreach (var a in adj) a.MarkProcessed(run.Id);

        if (run.RunType == PayrollRunType.FinalSettlement)
        {
            var leavers = await employees.ListAsync(new AdHocSpecification<Employee>(e => paidIds.Contains(e.Id)), ct);
            foreach (var e in leavers.Where(e => !e.IsFinalSettlementDone && e.LastWorkingDate is not null))
            {
                // Days paid out as leave encashment leave the balance, so a rehire or a rerun does not pay them again.
                var slip = paid.First(p => p.EmployeeId == e.Id);
                if (slip.Lines.Any(l => l.ComponentCode == "LEAVE_ENCASH"))
                {
                    var lwd = e.LastWorkingDate!.Value;
                    foreach (var b in (await balances.GetBalancesAsync(e.Id, lwd.Year, "en", ct)).Where(b => b.IsPaid && b.IsBalanceTracked && b.EncashOnExit && b.Available > 0))
                        await ledger.AddAsync(Domain.Leave.LeaveLedgerEntry.Create(run.TenantId, e.Id, b.LeaveTypeId, lwd.Year, lwd, Domain.Leave.LeaveLedgerEntryType.Encashment,
                            -b.Available, run.Id, "Encashed in final settlement"), ct);
                }
                e.MarkFinalSettlementDone();
            }
        }
    }
}

[RequirePermission(Permissions.Payroll.Publish), RequireModule(Modules.Payroll)]
public sealed record PublishPayrollRunCommand(Guid RunId) : ICommand, IPayrollRunRequest;

internal sealed class PublishPayrollRunHandler(IRepository<PayrollRun> runs, IClock clock) : IRequestHandler<PublishPayrollRunCommand>
{
    public async Task Handle(PublishPayrollRunCommand c, CancellationToken ct)
    {
        var run = await runs.FirstOrDefaultAsync(new PayrollRunWithPayslipsSpec(c.RunId), ct) ?? throw new NotFoundException("PayrollRun", c.RunId);
        run.Publish(clock.UtcNow);
    }
}

/// <summary>End-of-service (gratuity) estimate plus leave encashment for an employee.</summary>

internal sealed class EstimateEndOfServiceHandler(IReadStore db, IAccessService access, IPayrollCalculator calculator, Leave.ILeaveBalanceService balances, ISettingsResolver settings)
    : IRequestHandler<Employees.EstimateEndOfServiceQuery, Employees.EndOfServiceEstimateDto>
{
    public async Task<Employees.EndOfServiceEstimateDto> Handle(Employees.EstimateEndOfServiceQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Employees.SalaryView, ct);
        var e = await db.Query<Employee>().Include(x => x.SalaryHistory).ThenInclude(s => s.Components).Include(x => x.Contracts)
            .FirstOrDefaultAsync(x => x.Id == q.EmployeeId, ct) ?? throw new NotFoundException("Employee", q.EmployeeId);
        var eos = await calculator.EndOfServiceAsync(e, q.AsOf, q.TerminationType, ct);
        var cfg = await settings.GetAsync<PayrollSettings>("payroll.general", new SettingContext(e.CountryCode, e.LegalEntityId), ct);
        var salary = e.CurrentSalary(q.AsOf);
        var dailyBasic = (salary?.AmountOf(cfg.OvertimeBaseComponent) ?? 0) * 12m / 365m;
        var days = (await balances.GetBalancesAsync(e.Id, q.AsOf.Year, "en", ct)).Where(b => b.IsPaid && b.IsBalanceTracked && b.EncashOnExit && b.Available > 0).Sum(b => b.Available);
        var encash = Math.Round(dailyBasic * days, cfg.RoundingDecimals);
        return new Employees.EndOfServiceEstimateDto(eos.Amount, salary?.Currency ?? "", eos.ServiceYears, eos.Breakdown, days, encash, eos.Amount + encash);
    }
}
