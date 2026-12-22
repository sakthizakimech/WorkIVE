using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Workflow;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Leave;

public sealed record LeaveTypeDto(Guid Id, string Code, LocalizedText Name, string Color, bool IsPaid, LeaveUnit Unit, string? CountryCode, Guid? LegalEntityId, Gender? GenderRestriction,
    bool AllowHalfDay, bool AllowNegativeBalance, decimal MaxNegativeBalance, int? MaxConsecutiveDays, int MinNoticeDays, int? RequireAttachmentAfterDays, bool CountWeekends,
    bool CountHolidays, bool AllowOverlapWithTeam, int? MaxTeamAbsencePercent, bool IsBalanceTracked, bool AvailableDuringProbation, int? MaxTimesPerYear, string? EligibilityExpression, int SortOrder, bool IsActive);
public sealed record LeavePolicyDto(Guid Id, Guid LeaveTypeId, string Name, Guid? LegalEntityId, Guid? GradeId, EmploymentType? EmploymentType, AccrualFrequency AccrualFrequency,
    decimal AnnualEntitlement, Dictionary<int, decimal> ServiceTiers, bool ProRataOnJoin, bool ProRataOnExit, int MinServiceMonthsToAvail, decimal MaxCarryForward,
    int CarryForwardExpiryMonths, decimal? MaxBalanceCap, bool EncashmentAllowed, decimal MaxEncashmentDaysPerYear, bool EncashOnExit, decimal RoundingStep, DateOnly EffectiveFrom, DateOnly? EffectiveTo);
public sealed record LeaveRequestDto(Guid Id, Guid EmployeeId, string EmployeeName, string? EmployeePhoto, Guid LeaveTypeId, string LeaveTypeName, string Color, DateOnly StartDate, DateOnly EndDate,
    HalfDaySession StartSession, HalfDaySession EndSession, decimal Days, string? Reason, WorkflowStatus Status, Guid? WorkflowInstanceId, DateTime? SubmittedAt, Guid? AttachmentFileId);
public sealed record HolidayDto(Guid Id, DateOnly Date, LocalizedText Name, bool IsOptional, bool IsHalfDay);
public sealed record HolidayCalendarDto(Guid Id, string Name, string CountryCode, bool IsDefaultForCountry, IReadOnlyList<HolidayDto> Holidays);
public sealed record LedgerEntryDto(Guid Id, DateOnly EntryDate, LeaveLedgerEntryType EntryType, decimal Amount, string? Notes, Guid? ReferenceId);
public sealed record TeamCalendarEntry(Guid EmployeeId, string EmployeeName, string? PhotoUrl, DateOnly StartDate, DateOnly EndDate, decimal Days, string LeaveType, string Color, WorkflowStatus Status);
public sealed record TeamCalendarDto(IReadOnlyList<TeamCalendarEntry> Leaves, IReadOnlyList<HolidayDto> Holidays);
public sealed record LeaveDaysPreview(decimal Days, decimal Available, bool Sufficient, IReadOnlyList<string> Warnings);

// ======================= Balances & ledger =======================
[Authenticated, RequireModule(Modules.Leave)]
public sealed record GetLeaveBalancesQuery(Guid? EmployeeId = null, int? Year = null) : IQuery<IReadOnlyList<LeaveBalanceDto>>;
internal sealed class GetLeaveBalancesHandler(ILeaveBalanceService balances, ICurrentUser user, IAccessService access, IClock clock) : IRequestHandler<GetLeaveBalancesQuery, IReadOnlyList<LeaveBalanceDto>>
{
    public async Task<IReadOnlyList<LeaveBalanceDto>> Handle(GetLeaveBalancesQuery q, CancellationToken ct)
    {
        var employeeId = q.EmployeeId ?? user.RequireEmployeeId();
        if (employeeId != user.EmployeeId) await access.EnsureCanAccessEmployeeAsync(employeeId, Permissions.Leave.BalanceView, ct);
        return await balances.GetBalancesAsync(employeeId, q.Year ?? clock.UtcNow.Year, user.Culture, ct);
    }
}

[Authenticated, RequireModule(Modules.Leave)]
public sealed record GetLeaveLedgerQuery(Guid? EmployeeId, Guid LeaveTypeId, int? Year = null) : IQuery<IReadOnlyList<LedgerEntryDto>>;
internal sealed class GetLeaveLedgerHandler(IReadStore db, ICurrentUser user, IAccessService access, IClock clock) : IRequestHandler<GetLeaveLedgerQuery, IReadOnlyList<LedgerEntryDto>>
{
    public async Task<IReadOnlyList<LedgerEntryDto>> Handle(GetLeaveLedgerQuery q, CancellationToken ct)
    {
        var employeeId = q.EmployeeId ?? user.RequireEmployeeId();
        if (employeeId != user.EmployeeId) await access.EnsureCanAccessEmployeeAsync(employeeId, Permissions.Leave.BalanceView, ct);
        var year = q.Year ?? clock.UtcNow.Year;
        return await db.Query<LeaveLedgerEntry>().Where(l => l.EmployeeId == employeeId && l.LeaveTypeId == q.LeaveTypeId && l.Year == year)
            .OrderBy(l => l.EntryDate).ThenBy(l => l.CreatedAt)
            .Select(l => new LedgerEntryDto(l.Id, l.EntryDate, l.EntryType, l.Amount, l.Notes, l.ReferenceId)).ToListAsync(ct);
    }
}

[RequirePermission(Permissions.Leave.BalanceAdjust), RequireModule(Modules.Leave)]
public sealed record AdjustLeaveBalanceCommand(Guid EmployeeId, Guid LeaveTypeId, int Year, decimal Amount, LeaveLedgerEntryType EntryType, string Notes, DateOnly? ExpiresOn) : ICommand<Guid>;
public sealed class AdjustLeaveBalanceValidator : AbstractValidator<AdjustLeaveBalanceCommand>
{
    public AdjustLeaveBalanceValidator()
    {
        RuleFor(x => x.Amount).NotEqual(0);
        RuleFor(x => x.Notes).NotEmpty().MaximumLength(500);
        RuleFor(x => x.EntryType).Must(t => t is LeaveLedgerEntryType.Adjustment or LeaveLedgerEntryType.Opening).WithMessage("Only opening or adjustment entries can be posted manually.");
    }
}
internal sealed class AdjustLeaveBalanceHandler(IRepository<LeaveLedgerEntry> ledger, IAccessService access, ITenantContext tenant, IClock clock) : IRequestHandler<AdjustLeaveBalanceCommand, Guid>
{
    public async Task<Guid> Handle(AdjustLeaveBalanceCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Leave.BalanceAdjust, ct);
        var entry = LeaveLedgerEntry.Create(tenant.RequireTenantId(), c.EmployeeId, c.LeaveTypeId, c.Year, clock.TodayIn("UTC"), c.EntryType, c.Amount, null, c.Notes, c.ExpiresOn);
        await ledger.AddAsync(entry, ct);
        return entry.Id;
    }
}

// ======================= Apply / preview / cancel =======================
[RequirePermission(Permissions.Leave.RequestCreate, Permissions.Ess.RequestCreate), RequireModule(Modules.Leave)]
public sealed record PreviewLeaveDaysQuery(Guid? EmployeeId, Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, HalfDaySession StartSession, HalfDaySession EndSession) : IQuery<LeaveDaysPreview>;
internal sealed class PreviewLeaveDaysHandler(IReadStore db, IWorkCalendarService calendar, ILeaveBalanceService balances, ICurrentUser user) : IRequestHandler<PreviewLeaveDaysQuery, LeaveDaysPreview>
{
    public async Task<LeaveDaysPreview> Handle(PreviewLeaveDaysQuery q, CancellationToken ct)
    {
        var employeeId = q.EmployeeId ?? user.RequireEmployeeId();
        var type = await db.Query<LeaveType>().FirstOrDefaultAsync(t => t.Id == q.LeaveTypeId, ct) ?? throw new NotFoundException("LeaveType", q.LeaveTypeId);
        if (q.EndDate < q.StartDate) return new LeaveDaysPreview(0, 0, false, ["End date must be on or after start date."]);
        var cal = await calendar.GetForEmployeeAsync(employeeId, q.StartDate, q.EndDate, ct);
        var days = LeaveDaysCalculator.Calculate(q.StartDate, q.EndDate, q.StartSession, q.EndSession, type.CountWeekends, type.CountHolidays, cal.WeekendDays, cal.Holidays);
        var available = await balances.GetAvailableAsync(employeeId, type.Id, q.StartDate.Year, null, ct);
        var warnings = new List<string>();
        if (type.MaxConsecutiveDays is not null && days > type.MaxConsecutiveDays) warnings.Add($"Maximum {type.MaxConsecutiveDays} consecutive days allowed.");
        if (type.RequireAttachmentAfterDays is not null && days > type.RequireAttachmentAfterDays) warnings.Add("An attachment is required.");
        var floor = type.AllowNegativeBalance ? -type.MaxNegativeBalance : 0m;
        return new LeaveDaysPreview(days, available, !type.IsBalanceTracked || available - days >= floor, warnings);
    }
}

[RequirePermission(Permissions.Leave.RequestCreate, Permissions.Ess.RequestCreate), RequireModule(Modules.Leave)]
public sealed record ApplyLeaveCommand(Guid? EmployeeId, Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, HalfDaySession StartSession, HalfDaySession EndSession,
    string? Reason, Guid? AttachmentFileId, Guid? HandoverEmployeeId, string? ContactDuringLeave) : ICommand<Guid>;

public sealed class ApplyLeaveValidator : AbstractValidator<ApplyLeaveCommand>
{
    public ApplyLeaveValidator()
    {
        RuleFor(x => x.LeaveTypeId).NotEmpty();
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate);
        RuleFor(x => x.Reason).MaximumLength(1000);
        RuleFor(x => x).Must(x => x.EndDate.DayNumber - x.StartDate.DayNumber <= 366).WithMessage("Leave period cannot exceed one year.");
    }
}

internal sealed class ApplyLeaveHandler(
    IRepository<LeaveRequest> requests, IReadStore db, ICurrentUser user, IAccessService access, ITenantContext tenant, IWorkCalendarService calendar,
    ILeaveBalanceService balances, IWorkflowEngine workflow, IExpressionEvaluator evaluator, ISettingsProvider<LeaveSettings> settings, IClock clock) : IRequestHandler<ApplyLeaveCommand, Guid>
{
    public async Task<Guid> Handle(ApplyLeaveCommand c, CancellationToken ct)
    {
        var employeeId = c.EmployeeId ?? user.RequireEmployeeId();
        var onBehalf = employeeId != user.EmployeeId;
        if (onBehalf) await access.EnsureCanAccessEmployeeAsync(employeeId, Permissions.Leave.RequestCreate, ct);

        var employee = await db.Query<Employee>().FirstOrDefaultAsync(e => e.Id == employeeId, ct) ?? throw new NotFoundException("Employee", employeeId);
        if (!employee.IsActiveEmployee) throw new DomainException("Leave can only be applied for active employees.", "employee_inactive");
        var type = await db.Query<LeaveType>().FirstOrDefaultAsync(t => t.Id == c.LeaveTypeId, ct) ?? throw new NotFoundException("LeaveType", c.LeaveTypeId);
        if (!type.AppliesTo(employee.CountryCode, employee.LegalEntityId)) throw new DomainException("This leave type is not available to you.", "leave_type_unavailable");
        if (type.GenderRestriction is not null && type.GenderRestriction != employee.Gender) throw new DomainException("This leave type is not available to you.", "leave_type_gender");
        if (!type.AvailableDuringProbation && employee.Status == EmploymentStatus.Probation) throw new DomainException("This leave type is not available during probation.", "probation");

        var today = clock.TodayIn("UTC");
        var cfg = await settings.GetAsync(new SettingContext(employee.CountryCode, employee.LegalEntityId), ct);
        if (c.StartDate < today && (!cfg.AllowBackdatedRequests || today.DayNumber - c.StartDate.DayNumber > cfg.MaxBackdatedDays))
            throw new DomainException($"Backdated leave is allowed only up to {cfg.MaxBackdatedDays} days.", "backdated");

        if (!string.IsNullOrWhiteSpace(type.EligibilityExpression))
        {
            var vars = new Dictionary<string, object?>
            {
                ["yearsOfService"] = employee.YearsOfService(c.StartDate), ["gender"] = employee.Gender.ToString(), ["maritalStatus"] = employee.MaritalStatus.ToString(),
                ["countryCode"] = employee.CountryCode, ["employmentType"] = employee.EmploymentType.ToString(), ["status"] = employee.Status.ToString(),
                ["age"] = employee.AgeOn(c.StartDate) ?? 0
            };
            if (!evaluator.EvaluateBoolean(type.EligibilityExpression!, vars)) throw new DomainException("You are not eligible for this leave type.", "not_eligible");
        }

        var policy = await balances.ResolvePolicyAsync(employee, type.Id, c.StartDate, ct);
        if (policy is not null && policy.MinServiceMonthsToAvail > 0 && employee.HireDate.AddMonths(policy.MinServiceMonthsToAvail) > c.StartDate)
            throw new DomainException($"This leave can be availed after {policy.MinServiceMonthsToAvail} months of service.", "min_service");

        var overlapping = await db.Query<LeaveRequest>().AnyAsync(r => r.EmployeeId == employeeId && r.StartDate <= c.EndDate && c.StartDate <= r.EndDate &&
            (r.Status == WorkflowStatus.Submitted || r.Status == WorkflowStatus.InProgress || r.Status == WorkflowStatus.Approved), ct);
        if (overlapping) throw new DomainException("You already have a leave request overlapping these dates.", "overlap");

        if (type.MaxTimesPerYear is not null)
        {
            var times = await db.Query<LeaveRequest>().CountAsync(r => r.EmployeeId == employeeId && r.LeaveTypeId == type.Id && r.StartDate.Year == c.StartDate.Year &&
                (r.Status == WorkflowStatus.Approved || r.Status == WorkflowStatus.InProgress || r.Status == WorkflowStatus.Submitted), ct);
            if (times >= type.MaxTimesPerYear) throw new DomainException($"This leave can be taken at most {type.MaxTimesPerYear} times per year.", "max_times");
        }

        await EnsureTeamCapacityAsync(type, employee, c.StartDate, c.EndDate, ct);

        var cal = await calendar.GetForEmployeeAsync(employeeId, c.StartDate, c.EndDate, ct);
        var days = LeaveDaysCalculator.Calculate(c.StartDate, c.EndDate, c.StartSession, c.EndSession, type.CountWeekends, type.CountHolidays, cal.WeekendDays, cal.Holidays);
        var request = LeaveRequest.Draft(tenant.RequireTenantId(), employeeId, type, c.StartDate, c.EndDate, c.StartSession, c.EndSession, days, c.Reason,
            c.AttachmentFileId, c.HandoverEmployeeId, c.ContactDuringLeave);
        var available = await balances.GetAvailableAsync(employeeId, type.Id, c.StartDate.Year, null, ct);
        request.Submit(type, available, today, clock.UtcNow, onBehalf);
        await requests.AddAsync(request, ct);
        await workflow.SubmitAsync(request, $"{type.Name.Resolve(user.Culture)} – {employee.DisplayName}",
            $"{c.StartDate:dd MMM} – {c.EndDate:dd MMM yyyy} ({days:0.#} day{(days == 1 ? "" : "s")})", employeeId, ct);
        return request.Id;
    }

    private async Task EnsureTeamCapacityAsync(LeaveType type, Employee employee, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (type.AllowOverlapWithTeam && type.MaxTeamAbsencePercent is null) return;
        var deptSize = await db.Query<Employee>().CountAsync(e => e.DepartmentId == employee.DepartmentId && e.Status != EmploymentStatus.Terminated, ct);
        var teamLeaves = await (from r in db.Query<LeaveRequest>()
                                join e in db.Query<Employee>() on r.EmployeeId equals e.Id
                                where e.DepartmentId == employee.DepartmentId && e.Id != employee.Id && r.Status == WorkflowStatus.Approved && r.StartDate <= end && start <= r.EndDate
                                select new { r.StartDate, r.EndDate }).ToListAsync(ct);
        if (!type.AllowOverlapWithTeam && teamLeaves.Count > 0)
            throw new DomainException("A colleague in your department is already on leave during this period.", "team_overlap");
        if (type.MaxTeamAbsencePercent is { } pct && deptSize > 0)
        {
            for (var d = start; d <= end; d = d.AddDays(1))
            {
                var away = teamLeaves.Count(l => l.StartDate <= d && d <= l.EndDate) + 1;
                if (away * 100m / deptSize > pct)
                    throw new DomainException($"More than {pct}% of your department would be on leave on {d:dd MMM}.", "team_capacity");
            }
        }
    }
}

[Authenticated, RequireModule(Modules.Leave)]
public sealed record CancelLeaveCommand(Guid LeaveRequestId, string Reason) : ICommand;
internal sealed class CancelLeaveHandler(IRepository<LeaveRequest> repo, IWorkflowEngine workflow, ICurrentUser user, IAccessService access, ISettingsProvider<LeaveSettings> settings, IClock clock) : IRequestHandler<CancelLeaveCommand>
{
    public async Task Handle(CancelLeaveCommand c, CancellationToken ct)
    {
        var request = await repo.GetRequiredAsync(c.LeaveRequestId, ct);
        var isOwner = request.EmployeeId == user.EmployeeId;
        var isAdmin = await access.HasPermissionAsync(Permissions.Leave.RequestCancel, ct) && await access.CanAccessEmployeeAsync(request.EmployeeId, Permissions.Leave.RequestCancel, ct);
        if (!isOwner && !isAdmin) throw new ForbiddenException();
        if (request.Status is WorkflowStatus.Submitted or WorkflowStatus.InProgress or WorkflowStatus.Returned)
        {
            var instance = await workflow.FindBySubjectAsync(request.SubjectType, request.Id, ct) ?? throw new DomainException("Workflow not found for request.");
            await workflow.CancelAsync(instance.Id, c.Reason, ct);
            return;
        }
        var cfg = await settings.GetAsync(null, ct);
        if (!cfg.AllowCancellationOfApprovedLeave && !isAdmin) throw new DomainException("Approved leave cannot be cancelled. Contact HR.", "cancel_not_allowed");
        request.CancelApproved(c.Reason, clock.TodayIn("UTC"), isAdmin || cfg.AllowPastLeaveCancellation);
    }
}

// ======================= Listing =======================
[Authenticated, RequireModule(Modules.Leave)]
public sealed record GetMyLeaveRequestsQuery(int? Year, string? Cursor, int Take = 20) : IQuery<CursorPage<LeaveRequestDto>>;
internal sealed class GetMyLeaveRequestsHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyLeaveRequestsQuery, CursorPage<LeaveRequestDto>>
{
    public async Task<CursorPage<LeaveRequestDto>> Handle(GetMyLeaveRequestsQuery q, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var take = Math.Clamp(q.Take, 1, 100);
        var query = db.Query<LeaveRequest>().Where(r => r.EmployeeId == me);
        if (q.Year is not null) query = query.Where(r => r.StartDate.Year == q.Year);
        if (Cursor.Decode(q.Cursor) is { } c) query = query.Where(r => r.CreatedAt < c.SortKey || (r.CreatedAt == c.SortKey && r.Id.CompareTo(c.Id) < 0));
        var rows = await query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(take + 1).ToListAsync(ct);
        var dtos = await LeaveMapping.ToDtosAsync(db, rows.Take(take).ToList(), user.Culture, ct);
        var last = rows.Take(take).LastOrDefault();
        return new CursorPage<LeaveRequestDto>(dtos, rows.Count > take && last is not null ? Cursor.Encode(last.CreatedAt, last.Id) : null, rows.Count > take);
    }
}

[RequirePermission(Permissions.Leave.RequestView), RequireModule(Modules.Leave)]
public sealed record ListLeaveRequestsQuery(PageRequest Page, WorkflowStatus? Status, Guid? LeaveTypeId, DateOnly? From, DateOnly? To, Guid? DepartmentId) : IQuery<PagedResult<LeaveRequestDto>>;
internal sealed class ListLeaveRequestsHandler(IReadStore db, IAccessService access, ICurrentUser user) : IRequestHandler<ListLeaveRequestsQuery, PagedResult<LeaveRequestDto>>
{
    public async Task<PagedResult<LeaveRequestDto>> Handle(ListLeaveRequestsQuery q, CancellationToken ct)
    {
        var ids = await access.ScopedEmployeeIdsAsync(Permissions.Leave.RequestView, ct);
        var query = db.Query<LeaveRequest>().Where(r => ids.Contains(r.EmployeeId));
        if (q.Status is not null) query = query.Where(r => r.Status == q.Status);
        if (q.LeaveTypeId is not null) query = query.Where(r => r.LeaveTypeId == q.LeaveTypeId);
        if (q.From is not null) query = query.Where(r => r.EndDate >= q.From);
        if (q.To is not null) query = query.Where(r => r.StartDate <= q.To);
        if (q.DepartmentId is not null) query = query.Where(r => db.Query<Employee>().Any(e => e.Id == r.EmployeeId && e.DepartmentId == q.DepartmentId));
        if (!string.IsNullOrWhiteSpace(q.Page.Search)) query = query.Where(r => db.Query<Employee>().Any(e => e.Id == r.EmployeeId && (e.DisplayName.Contains(q.Page.Search) || e.EmployeeNumber.Contains(q.Page.Search))));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(r => r.StartDate).Skip(q.Page.Skip).Take(q.Page.SafePageSize).ToListAsync(ct);
        return new PagedResult<LeaveRequestDto>(await LeaveMapping.ToDtosAsync(db, rows, user.Culture, ct), total, q.Page.SafePage, q.Page.SafePageSize);
    }
}

[Authenticated, RequireModule(Modules.Leave)]
public sealed record GetLeaveRequestQuery(Guid Id) : IQuery<LeaveRequestDto>;
internal sealed class GetLeaveRequestHandler(IReadStore db, IAccessService access, ICurrentUser user) : IRequestHandler<GetLeaveRequestQuery, LeaveRequestDto>
{
    public async Task<LeaveRequestDto> Handle(GetLeaveRequestQuery q, CancellationToken ct)
    {
        var r = await db.Query<LeaveRequest>().FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("LeaveRequest", q.Id);
        if (r.EmployeeId != user.EmployeeId)
        {
            var isApprover = r.WorkflowInstanceId is not null && await db.Query<WorkflowTask>().AnyAsync(t => t.WorkflowInstanceId == r.WorkflowInstanceId && t.AssigneeUserId == user.UserId, ct);
            if (!isApprover) await access.EnsureCanAccessEmployeeAsync(r.EmployeeId, Permissions.Leave.RequestView, ct);
        }
        return (await LeaveMapping.ToDtosAsync(db, [r], user.Culture, ct))[0];
    }
}

/// <summary>Team calendar: approved and pending leave of the user's team/department plus holidays.</summary>
[Authenticated, RequireModule(Modules.Leave)]
public sealed record GetTeamCalendarQuery(DateOnly From, DateOnly To, Guid? DepartmentId) : IQuery<TeamCalendarDto>;
internal sealed class GetTeamCalendarHandler(IReadStore db, ICurrentUser user, IAccessService access, IWorkCalendarService calendar, ISettingsProvider<LeaveSettings> settings) : IRequestHandler<GetTeamCalendarQuery, TeamCalendarDto>
{
    public async Task<TeamCalendarDto> Handle(GetTeamCalendarQuery q, CancellationToken ct)
    {
        if (q.To < q.From || q.To.DayNumber - q.From.DayNumber > 62) throw new DomainException("Calendar range must be at most 62 days.");
        IQueryable<Guid> ids;
        if (await access.HasPermissionAsync(Permissions.Leave.RequestView, ct)) ids = await access.ScopedEmployeeIdsAsync(Permissions.Leave.RequestView, ct);
        else
        {
            var cfg = await settings.GetAsync(null, ct);
            if (!cfg.ShowTeamCalendarToEmployees) return new TeamCalendarDto([], []);
            var me = user.RequireEmployeeId();
            var mine = await db.Query<Employee>().Where(e => e.Id == me).Select(e => new { e.DepartmentId, e.ManagerId }).FirstAsync(ct);
            ids = db.Query<Employee>().Where(e => e.DepartmentId == mine.DepartmentId).Select(e => e.Id);
        }
        var query = from r in db.Query<LeaveRequest>()
                    join e in db.Query<Employee>() on r.EmployeeId equals e.Id
                    join t in db.Query<LeaveType>() on r.LeaveTypeId equals t.Id
                    where ids.Contains(r.EmployeeId) && r.StartDate <= q.To && q.From <= r.EndDate &&
                          (r.Status == WorkflowStatus.Approved || r.Status == WorkflowStatus.InProgress || r.Status == WorkflowStatus.Submitted)
                    select new { e.Id, e.DisplayName, e.PhotoUrl, e.DepartmentId, r.StartDate, r.EndDate, r.Days, t.Name, t.Color, r.Status };
        if (q.DepartmentId is not null) query = query.Where(x => x.DepartmentId == q.DepartmentId);
        var rows = await query.OrderBy(x => x.StartDate).Take(1000).ToListAsync(ct);
        var holidays = new List<HolidayDto>();
        if (user.EmployeeId is { } empId)
        {
            var cal = await calendar.GetForEmployeeAsync(empId, q.From, q.To, ct);
            holidays = await db.Query<Holiday>().Where(h => cal.Holidays.Contains(h.Date)).Select(h => new HolidayDto(h.Id, h.Date, h.Name, h.IsOptional, h.IsHalfDay)).Distinct().ToListAsync(ct);
        }
        return new TeamCalendarDto(rows.Select(x => new TeamCalendarEntry(x.Id, x.DisplayName, x.PhotoUrl, x.StartDate, x.EndDate, x.Days, x.Name.Resolve(user.Culture), x.Color, x.Status)).ToList(), holidays);
    }
}

// ======================= Configuration: types, policies, holidays =======================
[Authenticated, RequireModule(Modules.Leave)]
public sealed record ListLeaveTypesQuery(bool ForCurrentEmployee = false) : IQuery<IReadOnlyList<LeaveTypeDto>>;
internal sealed class ListLeaveTypesHandler(IReadStore db, ICurrentUser user) : IRequestHandler<ListLeaveTypesQuery, IReadOnlyList<LeaveTypeDto>>
{
    public async Task<IReadOnlyList<LeaveTypeDto>> Handle(ListLeaveTypesQuery q, CancellationToken ct)
    {
        var types = await db.Query<LeaveType>().OrderBy(t => t.SortOrder).ThenBy(t => t.Code).ToListAsync(ct);
        if (q.ForCurrentEmployee && user.EmployeeId is { } me)
        {
            var e = await db.Query<Employee>().Where(x => x.Id == me).Select(x => new { x.CountryCode, x.LegalEntityId, x.Gender }).FirstAsync(ct);
            types = types.Where(t => t.AppliesTo(e.CountryCode, e.LegalEntityId) && (t.GenderRestriction is null || t.GenderRestriction == e.Gender)).ToList();
        }
        return types.Select(LeaveMapping.ToDto).ToList();
    }
}

[RequirePermission(Permissions.Leave.TypeManage), RequireModule(Modules.Leave)]
public sealed record SaveLeaveTypeCommand(Guid? Id, string Code, LocalizedText Name, string Color, bool IsPaid, LeaveUnit Unit, string? CountryCode, Guid? LegalEntityId,
    Gender? GenderRestriction, bool AllowHalfDay, bool AllowNegativeBalance, decimal MaxNegativeBalance, int? MaxConsecutiveDays, int MinNoticeDays,
    int? RequireAttachmentAfterDays, bool CountWeekends, bool CountHolidays, bool AllowOverlapWithTeam, int? MaxTeamAbsencePercent, bool IsBalanceTracked,
    bool AvailableDuringProbation, int? MaxTimesPerYear, string? EligibilityExpression, int SortOrder, bool IsActive) : ICommand<Guid>;
public sealed class SaveLeaveTypeValidator : AbstractValidator<SaveLeaveTypeCommand>
{
    public SaveLeaveTypeValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).Must(n => n.ContainsKey("en")).WithMessage("English name required.");
        RuleFor(x => x.Color).Matches("^#[0-9A-Fa-f]{6}$");
        RuleFor(x => x.EligibilityExpression).Must(e => Common.Rules.ExpressionEvaluator.Validate(e!) is null).When(x => !string.IsNullOrWhiteSpace(x.EligibilityExpression)).WithMessage("Invalid eligibility expression.");
    }
}
internal sealed class SaveLeaveTypeHandler(IRepository<LeaveType> repo, ITenantContext tenant) : IRequestHandler<SaveLeaveTypeCommand, Guid>
{
    public async Task<Guid> Handle(SaveLeaveTypeCommand c, CancellationToken ct)
    {
        LeaveType t;
        if (c.Id is null)
        {
            if (await repo.AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Leave type '{c.Code}' already exists.");
            t = LeaveType.Create(tenant.RequireTenantId(), c.Code, c.Name, c.IsPaid, c.Color, c.CountryCode, c.LegalEntityId, c.Unit);
            await repo.AddAsync(t, ct);
        }
        else t = await repo.GetRequiredAsync(c.Id.Value, ct);
        t.Rename(c.Name, c.Color, c.IsPaid, c.SortOrder, c.IsActive);
        t.Configure(c.AllowHalfDay, c.AllowNegativeBalance, c.MaxNegativeBalance, c.MaxConsecutiveDays, c.MinNoticeDays, c.RequireAttachmentAfterDays, c.CountWeekends,
            c.CountHolidays, c.AllowOverlapWithTeam, c.MaxTeamAbsencePercent, c.IsBalanceTracked, c.AvailableDuringProbation, c.MaxTimesPerYear, c.GenderRestriction, c.EligibilityExpression);
        return t.Id;
    }
}

[RequirePermission(Permissions.Leave.PolicyManage), RequireModule(Modules.Leave)]
public sealed record ListLeavePoliciesQuery(Guid? LeaveTypeId) : IQuery<IReadOnlyList<LeavePolicyDto>>;
internal sealed class ListLeavePoliciesHandler(IReadStore db) : IRequestHandler<ListLeavePoliciesQuery, IReadOnlyList<LeavePolicyDto>>
{
    public async Task<IReadOnlyList<LeavePolicyDto>> Handle(ListLeavePoliciesQuery q, CancellationToken ct) =>
        (await db.Query<LeavePolicy>().Where(p => q.LeaveTypeId == null || p.LeaveTypeId == q.LeaveTypeId).OrderBy(p => p.Name).ToListAsync(ct))
        .Select(p => new LeavePolicyDto(p.Id, p.LeaveTypeId, p.Name, p.LegalEntityId, p.GradeId, p.EmploymentType, p.AccrualFrequency, p.AnnualEntitlement, p.ServiceTiers,
            p.ProRataOnJoin, p.ProRataOnExit, p.MinServiceMonthsToAvail, p.MaxCarryForward, p.CarryForwardExpiryMonths, p.MaxBalanceCap, p.EncashmentAllowed,
            p.MaxEncashmentDaysPerYear, p.EncashOnExit, p.RoundingStep, p.EffectiveFrom, p.EffectiveTo)).ToList();
}

[RequirePermission(Permissions.Leave.PolicyManage), RequireModule(Modules.Leave)]
public sealed record SaveLeavePolicyCommand(Guid? Id, Guid LeaveTypeId, string Name, Guid? LegalEntityId, Guid? GradeId, EmploymentType? EmploymentType, AccrualFrequency AccrualFrequency,
    decimal AnnualEntitlement, Dictionary<int, decimal>? ServiceTiers, bool ProRataOnJoin, bool ProRataOnExit, int MinServiceMonthsToAvail, decimal MaxCarryForward,
    int CarryForwardExpiryMonths, decimal? MaxBalanceCap, bool EncashmentAllowed, decimal MaxEncashmentDaysPerYear, bool EncashOnExit, decimal RoundingStep, DateOnly EffectiveFrom) : ICommand<Guid>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}
internal sealed class SaveLeavePolicyHandler(IRepository<LeavePolicy> repo, ITenantContext tenant) : IRequestHandler<SaveLeavePolicyCommand, Guid>
{
    /// <summary>Policies are effective-dated: editing creates a new version and closes the previous one.</summary>
    public async Task<Guid> Handle(SaveLeavePolicyCommand c, CancellationToken ct)
    {
        if (c.Id is not null)
        {
            var existing = await repo.GetRequiredAsync(c.Id.Value, ct);
            if (c.EffectiveFrom <= existing.EffectiveFrom) throw new DomainException("A new policy version must start after the current version.", "policy_version");
            existing.End(c.EffectiveFrom.AddDays(-1));
        }
        var p = LeavePolicy.Create(tenant.RequireTenantId(), c.LeaveTypeId, c.Name, c.AccrualFrequency, c.AnnualEntitlement, c.EffectiveFrom, c.LegalEntityId, c.GradeId);
        p.Configure(c.ProRataOnJoin, c.ProRataOnExit, c.MinServiceMonthsToAvail, c.MaxCarryForward, c.CarryForwardExpiryMonths, c.MaxBalanceCap, c.EncashmentAllowed,
            c.MaxEncashmentDaysPerYear, c.EncashOnExit, c.RoundingStep, c.ServiceTiers, c.EmploymentType);
        await repo.AddAsync(p, ct);
        return p.Id;
    }
}

[Authenticated, RequireModule(Modules.Leave)]
public sealed record ListHolidayCalendarsQuery(int? Year) : IQuery<IReadOnlyList<HolidayCalendarDto>>;
internal sealed class ListHolidayCalendarsHandler(IReadStore db) : IRequestHandler<ListHolidayCalendarsQuery, IReadOnlyList<HolidayCalendarDto>>
{
    public async Task<IReadOnlyList<HolidayCalendarDto>> Handle(ListHolidayCalendarsQuery q, CancellationToken ct)
    {
        var calendars = await db.Query<HolidayCalendar>().Include(c => c.Holidays).OrderBy(c => c.Name).ToListAsync(ct);
        return calendars.Select(c => new HolidayCalendarDto(c.Id, c.Name, c.CountryCode, c.IsDefaultForCountry,
            c.Holidays.Where(h => q.Year is null || h.Date.Year == q.Year).Select(h => new HolidayDto(h.Id, h.Date, h.Name, h.IsOptional, h.IsHalfDay)).ToList())).ToList();
    }
}

[Authenticated, RequireModule(Modules.Leave)]
public sealed record GetMyHolidaysQuery(int Year) : IQuery<IReadOnlyList<HolidayDto>>;
internal sealed class GetMyHolidaysHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyHolidaysQuery, IReadOnlyList<HolidayDto>>
{
    public async Task<IReadOnlyList<HolidayDto>> Handle(GetMyHolidaysQuery q, CancellationToken ct)
    {
        var employeeId = user.RequireEmployeeId();
        var e = await db.Query<Employee>().Where(x => x.Id == employeeId).Select(x => new { x.CountryCode, x.BranchId }).FirstAsync(ct);
        var branchCal = e.BranchId is null ? null : await db.Query<Domain.Organization.Branch>().Where(b => b.Id == e.BranchId).Select(b => b.HolidayCalendarId).FirstOrDefaultAsync(ct);
        var calId = branchCal ?? await db.Query<HolidayCalendar>().Where(c => c.CountryCode == e.CountryCode && c.IsDefaultForCountry).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        if (calId is null) return [];
        return await db.Query<Holiday>().Where(h => h.HolidayCalendarId == calId && h.Date.Year == q.Year).OrderBy(h => h.Date)
            .Select(h => new HolidayDto(h.Id, h.Date, h.Name, h.IsOptional, h.IsHalfDay)).ToListAsync(ct);
    }
}

[RequirePermission(Permissions.Leave.HolidayManage), RequireModule(Modules.Leave)]
public sealed record SaveHolidayCalendarCommand(Guid? Id, string Name, string CountryCode, bool IsDefaultForCountry, IReadOnlyList<HolidayInput>? Holidays, int? CopyFromYear, int? CopyToYear) : ICommand<Guid>;
public sealed record HolidayInput(DateOnly Date, LocalizedText Name, bool IsOptional, bool IsHalfDay);
internal sealed class SaveHolidayCalendarHandler(IRepository<HolidayCalendar> repo, ITenantContext tenant) : IRequestHandler<SaveHolidayCalendarCommand, Guid>
{
    public async Task<Guid> Handle(SaveHolidayCalendarCommand c, CancellationToken ct)
    {
        HolidayCalendar cal;
        if (c.Id is null) { cal = HolidayCalendar.Create(tenant.RequireTenantId(), c.Name, c.CountryCode, c.IsDefaultForCountry); await repo.AddAsync(cal, ct); }
        else
        {
            cal = await repo.FirstOrDefaultAsync(new AdHocSpecification<HolidayCalendar>(x => x.Id == c.Id, false, nameof(HolidayCalendar.Holidays)), ct) ?? throw new NotFoundException("HolidayCalendar", c.Id);
            cal.Rename(c.Name, c.IsDefaultForCountry);
        }
        if (c.Holidays is not null)
        {
            var years = c.Holidays.Select(h => h.Date.Year).Distinct().ToList();
            foreach (var existing in cal.Holidays.Where(h => years.Contains(h.Date.Year)).ToList()) cal.RemoveHoliday(existing.Id);
            foreach (var h in c.Holidays) cal.AddHoliday(h.Date, h.Name, h.IsOptional, h.IsHalfDay);
        }
        if (c.CopyFromYear is not null && c.CopyToYear is not null) cal.CopyYear(c.CopyFromYear.Value, c.CopyToYear.Value);
        return cal.Id;
    }
}

internal static class LeaveMapping
{
    public static LeaveTypeDto ToDto(LeaveType t) => new(t.Id, t.Code, t.Name, t.Color, t.IsPaid, t.Unit, t.CountryCode, t.LegalEntityId, t.GenderRestriction, t.AllowHalfDay,
        t.AllowNegativeBalance, t.MaxNegativeBalance, t.MaxConsecutiveDays, t.MinNoticeDays, t.RequireAttachmentAfterDays, t.CountWeekends, t.CountHolidays, t.AllowOverlapWithTeam,
        t.MaxTeamAbsencePercent, t.IsBalanceTracked, t.AvailableDuringProbation, t.MaxTimesPerYear, t.EligibilityExpression, t.SortOrder, t.IsActive);

    public static async Task<IReadOnlyList<LeaveRequestDto>> ToDtosAsync(IReadStore db, IReadOnlyList<LeaveRequest> rows, string culture, CancellationToken ct)
    {
        var empIds = rows.Select(r => r.EmployeeId).Distinct().ToList();
        var typeIds = rows.Select(r => r.LeaveTypeId).Distinct().ToList();
        var emps = await db.Query<Employee>().Where(e => empIds.Contains(e.Id)).Select(e => new { e.Id, e.DisplayName, e.PhotoUrl }).ToDictionaryAsync(e => e.Id, ct);
        var types = await db.Query<LeaveType>().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        return rows.Select(r => new LeaveRequestDto(r.Id, r.EmployeeId, emps.GetValueOrDefault(r.EmployeeId)?.DisplayName ?? "", emps.GetValueOrDefault(r.EmployeeId)?.PhotoUrl,
            r.LeaveTypeId, types.GetValueOrDefault(r.LeaveTypeId)?.Name.Resolve(culture) ?? "", types.GetValueOrDefault(r.LeaveTypeId)?.Color ?? "#999999",
            r.StartDate, r.EndDate, r.StartSession, r.EndSession, r.Days, r.Reason, r.Status, r.WorkflowInstanceId, r.SubmittedAt, r.AttachmentFileId)).ToList();
    }
}
