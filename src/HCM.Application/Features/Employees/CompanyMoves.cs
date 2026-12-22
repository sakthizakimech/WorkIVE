using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Leave;
using HCM.Application.Features.Organization;
using HCM.Application.Features.Payroll;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Employees;

/// <summary>Pay components created on first use for amounts the system raises itself (settlements, advances).</summary>
internal static class SystemComponents
{
    public static async Task EnsureAsync(IRepository<PayComponent> repo, Guid tenantId, string code, string en, string ar, bool taxable, int order, CancellationToken ct)
    {
        if (await repo.AnyAsync(p => p.Code == code, ct)) return;
        var c = PayComponent.Create(tenantId, code, LocalizedText.Of(en, ar), PayComponentType.Earning, CalculationMethod.Input, calcOrder: order, payslipOrder: order);
        c.Configure(taxable, recurring: false, prorated: false, gratuity: false, socialSecurity: false, showOnPayslip: true, RoundingRule.Nearest, 2, null, null);
        await repo.AddAsync(c, ct);
    }
}

// ======================= Inter-company transfer =======================
public sealed record InterCompanyTransferDto(Guid Id, Guid EmployeeId, Guid FromLegalEntityId, string FromLegalEntityName, Guid ToLegalEntityId, string ToLegalEntityName,
    DateOnly EffectiveDate, TransferServiceMode Mode, TransferLeaveHandling LeaveHandling, string PreviousEmployeeNumber, string NewEmployeeNumber,
    decimal SettledGratuity, decimal EncashedLeaveDays, decimal EncashedLeaveAmount, decimal ForfeitedLeaveDays, string? Notes);

/// <summary>
/// Moves an employee to another company of the group on <paramref name="EffectiveDate"/> (the first day there). Service either continues
/// or is settled by the old company, which then pays the gratuity (and encashed leave) in its payroll for the month before the move. Unused
/// leave is carried, encashed or forfeited. The new company may give a new employee number, contract and salary; payroll splits the
/// transfer month between the two companies, and pay and tax to date carry over within the same country.
/// </summary>
[RequirePermission(Permissions.Employees.Transfer)]
public sealed record TransferToCompanyCommand(Guid EmployeeId, Guid LegalEntityId, DateOnly EffectiveDate, TransferServiceMode Mode, TransferLeaveHandling LeaveHandling,
    Guid DepartmentId, Guid? BranchId, Guid? PositionId, Guid? GradeId, Guid? ManagerId, Guid? CostCenterId, string JobTitle, string? NewEmployeeNumber,
    ContractType? ContractType, DateOnly? ContractEndDate, string? Currency, List<SalaryLineInput>? Salary, Dictionary<Guid, Guid>? Dimensions, string? Notes)
    : ICommand<InterCompanyTransferDto>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class TransferToCompanyValidator : AbstractValidator<TransferToCompanyCommand>
{
    public TransferToCompanyValidator()
    {
        RuleFor(x => x.JobTitle).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NewEmployeeNumber).MaximumLength(30);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.Currency).NotEmpty().When(x => x.Salary is { Count: > 0 });
    }
}

internal sealed class TransferToCompanyHandler(IRepository<Employee> employees, IRepository<InterCompanyTransfer> transfers, IRepository<PayrollAdjustment> adjustments,
    IRepository<PayComponent> components, IRepository<GratuityOpening> openings, IRepository<LeaveLedgerEntry> ledger, IReadStore db, IAccessService access,
    IPayrollCalculator calculator, ILeaveBalanceService balances, ISettingsResolver settings, INumberSequenceService sequences, IClock clock, ITenantContext tenant)
    : IRequestHandler<TransferToCompanyCommand, InterCompanyTransferDto>
{
    public async Task<InterCompanyTransferDto> Handle(TransferToCompanyCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.Transfer, ct);
        var tenantId = tenant.RequireTenantId();
        var e = await employees.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (e.Status is EmploymentStatus.Terminated or EmploymentStatus.OnNotice) throw new DomainException("Only a current employee not serving notice can move company.", "not_active");
        if (e.PendingJobFrom is not null) throw new DomainException("The employee already has a scheduled job change.", "pending_job_change");
        var from = await db.Query<LegalEntity>().FirstAsync(l => l.Id == e.LegalEntityId, ct);
        var to = await db.Query<LegalEntity>().FirstOrDefaultAsync(l => l.Id == c.LegalEntityId, ct) ?? throw new NotFoundException("LegalEntity", c.LegalEntityId);
        if (from.Id == to.Id) throw new DomainException("The employee is already in this company.", "same_company");
        // An assignment in the new company becomes the main job: it ends the day before the move (or goes, if it had not started yet).
        foreach (var a in e.SecondaryAssignments.Where(a => a.LegalEntityId == to.Id && (a.EndDate is null || a.EndDate >= c.EffectiveDate)).ToList())
            if (a.StartDate < c.EffectiveDate) e.EndSecondaryAssignment(a.Id, c.EffectiveDate.AddDays(-1));
            else e.RemoveSecondaryAssignment(a.Id);
        if (!await db.Query<Department>().AnyAsync(d => d.Id == c.DepartmentId && d.LegalEntityId == to.Id, ct))
            throw new DomainException("Department does not belong to the new company.", "invalid_department");
        // The old company must also be within the user's reach.
        await access.EnsureLegalEntityAsync(from.Id, [Permissions.Employees.Transfer], ct);

        var previousNumber = e.EmployeeNumber;
        var number = string.IsNullOrWhiteSpace(c.NewEmployeeNumber) ? previousNumber : c.NewEmployeeNumber.Trim();
        if (number != previousNumber && await employees.AnyAsync(x => x.EmployeeNumber == number && x.Id != e.Id, ct))
            throw new ConflictException($"Employee number {number} already exists.");

        var lastDay = c.EffectiveDate.AddDays(-1);
        var transfer = InterCompanyTransfer.Create(tenantId, e.Id, from.Id, to.Id, c.EffectiveDate, c.Mode, c.LeaveHandling, previousNumber, number, c.Notes);
        var cfg = await settings.GetAsync<PayrollSettings>("payroll.general", new SettingContext(from.CountryCode, from.Id), ct);
        var reference = $"Transfer to {to.Code} on {c.EffectiveDate:yyyy-MM-dd}";

        // Settlement by the old company, in its payroll for the month of the last day there.
        decimal gratuity = 0, encashDays = 0, encashAmount = 0, forfeitDays = 0;
        if (c.Mode == TransferServiceMode.SettleAndRestart)
        {
            var eos = await calculator.EndOfServiceAsync(e, lastDay, TerminationType.Termination, ct);
            gratuity = eos.Amount;
            if (gratuity > 0)
            {
                await SystemComponents.EnsureAsync(components, tenantId, "GRATUITY_SETTLE", "Gratuity settled on transfer", "مكافأة مسددة عند النقل", false, 805, ct);
                await adjustments.AddAsync(PayrollAdjustment.Create(tenantId, e.Id, lastDay.Year, lastDay.Month, "GRATUITY_SETTLE", gratuity, reference).ForCompany(from.Id), ct);
            }
            // Service restarts with the new company: earlier openings and advances belong to the settled period.
            await SaveGratuityOpeningHandler.Upsert(openings, tenantId, e.Id, ct, o => o.Set(c.EffectiveDate, 0, 0, null, $"Restarted on transfer to {to.Code}"));
        }
        if (c.LeaveHandling != TransferLeaveHandling.Carry)
        {
            var salary = e.CurrentSalary(lastDay);
            var dailyBasic = (salary?.AmountOf(cfg.OvertimeBaseComponent) ?? 0) * 12m / 365m;
            foreach (var b in (await balances.GetBalancesAsync(e.Id, lastDay.Year, "en", ct)).Where(b => b.IsPaid && b.IsBalanceTracked && b.Available > 0))
            {
                var encash = c.LeaveHandling == TransferLeaveHandling.Encash;
                await ledger.AddAsync(LeaveLedgerEntry.Create(tenantId, e.Id, b.LeaveTypeId, lastDay.Year, lastDay,
                    encash ? LeaveLedgerEntryType.Encashment : LeaveLedgerEntryType.Adjustment, -b.Available, null, encash ? $"Encashed: {reference}" : $"Forfeited: {reference}"), ct);
                if (encash) encashDays += b.Available; else forfeitDays += b.Available;
            }
            if (encashDays > 0)
            {
                encashAmount = Math.Round(dailyBasic * encashDays, cfg.RoundingDecimals);
                await SystemComponents.EnsureAsync(components, tenantId, "LEAVE_ENCASH", "Leave encashment", "بدل الإجازات", true, 810, ct);
                if (encashAmount > 0)
                    await adjustments.AddAsync(PayrollAdjustment.Create(tenantId, e.Id, lastDay.Year, lastDay.Month, "LEAVE_ENCASH", encashAmount, $"{encashDays:0.##} day(s): {reference}")
                        .ForCompany(from.Id), ct);
            }
        }
        transfer.RecordSettlement(gratuity, encashDays, encashAmount, forfeitDays);

        // The move itself: job in the new company (dimensions carried where they apply), number, contract and salary.
        var carried = c.Dimensions ?? e.Dimensions.ToDictionary(d => d.DimensionId, d => d.DimensionValueId);
        var dims = await DimensionRules.ValidateAsync(db, carried, true, ct, to.Id);
        var job = new JobDetails(to.Id, c.BranchId, c.DepartmentId, null, c.PositionId, c.GradeId, c.ManagerId, c.CostCenterId, c.JobTitle, null, dims);
        var today = await JobChangeApplier.TodayAsync(db, clock, ct);
        e.Transfer(job, c.EffectiveDate, reference, to.CountryCode, today);
        if (number != previousNumber) e.ChangeNumber(number);
        if (c.ContractType is { } type)
        {
            var current = e.CurrentContract(lastDay);
            e.AddContract(await sequences.NextAsync("CONTRACT", ct, to.Code), type, e.EmploymentType, c.EffectiveDate, c.ContractEndDate,
                current?.NoticePeriodDays ?? 30, 0, current?.WeeklyHours ?? 40, null);
        }
        if (c.Salary is { Count: > 0 })
            e.ChangeSalary(c.Currency!, c.EffectiveDate, SalaryChangeReason.Transfer, c.Salary.Select(s => (s.ComponentCode, s.Amount)));

        // Steps for HR in both companies.
        var due = c.EffectiveDate;
        e.AddChecklistItem(ChecklistKind.Onboarding, $"Issue {to.Name} employment contract", "HR", due, false);
        e.AddChecklistItem(ChecklistKind.Onboarding, $"Update work permit / visa sponsorship to {to.Name}", "HR", due, false);
        e.AddChecklistItem(ChecklistKind.Onboarding, $"Register with {to.Name} payroll, pension and social security", "Payroll", due, false);
        e.AddChecklistItem(ChecklistKind.Onboarding, $"Deregister from {from.Name} social security and hand over assets", "HR", due, false);

        await EmployeeScope.EnsureWithinAsync(access, e, Permissions.Employees.Transfer, ct);
        await transfers.AddAsync(transfer, ct);
        await access.InvalidateAsync(tenantId, null, ct);
        return ToDto(transfer, from.Name, to.Name);
    }

    internal static InterCompanyTransferDto ToDto(InterCompanyTransfer t, string fromName, string toName) => new(t.Id, t.EmployeeId, t.FromLegalEntityId, fromName,
        t.ToLegalEntityId, toName, t.EffectiveDate, t.Mode, t.LeaveHandling, t.PreviousEmployeeNumber, t.NewEmployeeNumber, t.SettledGratuity, t.EncashedLeaveDays,
        t.EncashedLeaveAmount, t.ForfeitedLeaveDays, t.Notes);
}

[RequirePermission(Permissions.Employees.View)]
public sealed record ListCompanyTransfersQuery(Guid EmployeeId) : IQuery<IReadOnlyList<InterCompanyTransferDto>>;

internal sealed class ListCompanyTransfersHandler(IReadStore db, IAccessService access) : IRequestHandler<ListCompanyTransfersQuery, IReadOnlyList<InterCompanyTransferDto>>
{
    public async Task<IReadOnlyList<InterCompanyTransferDto>> Handle(ListCompanyTransfersQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Employees.View, ct);
        var names = await db.Query<LegalEntity>().ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        return (await db.Query<InterCompanyTransfer>().Where(t => t.EmployeeId == q.EmployeeId).OrderByDescending(t => t.EffectiveDate).ToListAsync(ct))
            .Select(t => TransferToCompanyHandler.ToDto(t, names.GetValueOrDefault(t.FromLegalEntityId) ?? "", names.GetValueOrDefault(t.ToLegalEntityId) ?? "")).ToList();
    }
}

// ======================= Rehire =======================
/// <summary>
/// Re-employs a former employee on the same record (history, documents and bank details kept). With <paramref name="ContinuousService"/>
/// the earlier service counts for gratuity (for example a return within a short break under company policy); otherwise service starts afresh.
/// </summary>
[RequirePermission(Permissions.Employees.Create)]
public sealed record RehireEmployeeCommand(Guid EmployeeId, DateOnly HireDate, EmploymentType EmploymentType, Guid LegalEntityId, Guid DepartmentId, Guid? BranchId,
    Guid? PositionId, Guid? GradeId, Guid? ManagerId, Guid? CostCenterId, string JobTitle, int ProbationMonths, ContractType ContractType, DateOnly? ContractEndDate,
    int NoticePeriodDays, decimal WeeklyHours, string Currency, List<SalaryLineInput> Salary, bool ContinuousService = false, string? NewEmployeeNumber = null,
    Dictionary<Guid, Guid>? Dimensions = null) : ICommand, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

public sealed class RehireEmployeeValidator : AbstractValidator<RehireEmployeeCommand>
{
    public RehireEmployeeValidator()
    {
        RuleFor(x => x.JobTitle).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ProbationMonths).InclusiveBetween(0, 12);
        RuleFor(x => x.Salary).NotEmpty();
        RuleFor(x => x.Currency).NotEmpty().Length(3);
    }
}

internal sealed class RehireEmployeeHandler(IRepository<Employee> employees, IRepository<GratuityOpening> openings, IReadStore db, IAccessService access,
    IFeatureGate gate, INumberSequenceService sequences, ISettingsProvider<EmployeeSettings> settings, IIdentityService identity, ITenantContext tenant)
    : IRequestHandler<RehireEmployeeCommand>
{
    public async Task Handle(RehireEmployeeCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Employees.View, ct);
        await gate.EnsureEmployeeCapacityAsync(1, ct);
        var tenantId = tenant.RequireTenantId();
        var e = await employees.FirstOrDefaultAsync(new EmployeeWithDetailsSpec(c.EmployeeId), ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        var le = await db.Query<LegalEntity>().FirstOrDefaultAsync(l => l.Id == c.LegalEntityId, ct) ?? throw new NotFoundException("LegalEntity", c.LegalEntityId);
        if (!await db.Query<Department>().AnyAsync(d => d.Id == c.DepartmentId && d.LegalEntityId == le.Id, ct))
            throw new DomainException("Department does not belong to the selected legal entity.", "invalid_department");
        if (e.Status == EmploymentStatus.Terminated && !e.IsFinalSettlementDone && e.LastWorkingDate is not null
            && await db.Query<PayrollRun>().AnyAsync(r => r.RunType == PayrollRunType.FinalSettlement && r.RunStatus != PayrollRunStatus.Cancelled
                && db.Query<Payslip>().Any(p => p.PayrollRunId == r.Id && p.EmployeeId == e.Id) && r.RunStatus != PayrollRunStatus.Locked && r.RunStatus != PayrollRunStatus.Published, ct))
            throw new DomainException("Finish the previous final settlement before rehiring.", "settlement_open");

        var previousHire = e.HireDate;
        var dims = await DimensionRules.ValidateAsync(db, c.Dimensions, true, ct, le.Id);
        var job = new JobDetails(le.Id, c.BranchId, c.DepartmentId, null, c.PositionId, c.GradeId, c.ManagerId, c.CostCenterId, c.JobTitle, null, dims);
        var cfg = await settings.GetAsync(new SettingContext(le.CountryCode, le.Id), ct);
        await PositionControl.EnsureVacancyAsync(db, cfg, c.PositionId, e.Id, ct);
        e.Rehire(c.HireDate, job, le.CountryCode, c.EmploymentType, c.ProbationMonths > 0 ? c.HireDate.AddMonths(c.ProbationMonths).AddDays(-1) : null);
        if (!string.IsNullOrWhiteSpace(c.NewEmployeeNumber) && c.NewEmployeeNumber.Trim() != e.EmployeeNumber)
        {
            if (await employees.AnyAsync(x => x.EmployeeNumber == c.NewEmployeeNumber.Trim() && x.Id != e.Id, ct)) throw new ConflictException($"Employee number {c.NewEmployeeNumber} already exists.");
            e.ChangeNumber(c.NewEmployeeNumber.Trim());
        }
        e.AddContract(await sequences.NextAsync("CONTRACT", ct, le.Code), c.ContractType, c.EmploymentType, c.HireDate, c.ContractEndDate, c.NoticePeriodDays,
            c.ProbationMonths, c.WeeklyHours, null);
        e.ChangeSalary(c.Currency, c.HireDate, SalaryChangeReason.Rehire, c.Salary.Select(s => (s.ComponentCode, s.Amount)));
        var order = 0;
        foreach (var task in cfg.DefaultOnboardingTasks) e.AddChecklistItem(ChecklistKind.Onboarding, task, "HR", c.HireDate.AddDays(7 + order++), false);

        // Gratuity: continuous service counts from the first hire; otherwise earlier openings and advances no longer apply.
        // Gratuity already paid for the earlier period (final settlement and advances) is deducted when service is continuous; service settled
        // on an earlier inter-company transfer stays excluded by that transfer.
        var paidBefore = !c.ContinuousService ? 0 : await (from l in db.Query<PayslipLine>()
                                                         join p in db.Query<Payslip>() on l.PayslipId equals p.Id
                                                         join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                                                         where p.EmployeeId == e.Id && (l.ComponentCode == "EOS" || l.ComponentCode == "GRATUITY_ADV")
                                                               && (r.RunStatus == PayrollRunStatus.Locked || r.RunStatus == PayrollRunStatus.Published)
                                                         select l.Amount).SumAsync(ct);
        await SaveGratuityOpeningHandler.Upsert(openings, tenantId, e.Id, ct, o => o.Set(c.HireDate, 0, paidBefore, c.ContinuousService ? previousHire : null,
            c.ContinuousService ? $"Rehired with continuous service from {previousHire:yyyy-MM-dd}" : "Rehired: service restarts"));
        await EmployeeScope.EnsureWithinAsync(access, e, Permissions.Employees.Create, ct);
        // The sign-in switched off at separation works again.
        if (e.UserId is not null) await identity.SetActiveAsync(e.UserId.Value, true, ct);
        await access.InvalidateAsync(tenantId, null, ct);
    }
}
