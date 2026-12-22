using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Leave;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Attendance;

/// <summary>Where a planned day comes from: the roster for that date, the standing shift assignment, or the default shift.</summary>
public enum PlanOrigin { Roster, Assignment, Default }

public sealed record PlannedDay(RosterDayType Type, Shift? Shift, Guid? PostId, PlanOrigin Origin, bool IsDraft, bool IsHoliday, string? LeaveName, string? Notes)
{
    public bool IsWorking => Type == RosterDayType.Work && Shift is not null;
}

public sealed record RosterPerson(Guid Id, string Number, string Name, string JobTitle, Guid DepartmentId, Guid? BranchId, Guid LegalEntityId, string CountryCode, DateOnly HireDate, DateOnly? LastWorkingDate)
{
    public bool EmployedOn(DateOnly d) => HireDate <= d && (LastWorkingDate is null || LastWorkingDate >= d);
}

/// <summary>Everything needed to answer "what does this person do on this day" for a group of people over a period, loaded once.</summary>
public sealed class RosterWindow
{
    internal Dictionary<Guid, RosterPerson> People { get; init; } = [];
    internal Dictionary<(Guid, DateOnly), RosterDay> Days { get; init; } = [];
    internal ILookup<Guid, ShiftAssignment> Assignments { get; init; } = default!;
    internal ILookup<Guid, (DateOnly From, DateOnly To, string Name)> Leaves { get; init; } = default!;
    internal Dictionary<(string, Guid?), WorkCalendar> Calendars { get; init; } = [];
    internal Dictionary<Guid, Shift> Shifts { get; init; } = [];
    internal Shift? DefaultShift { get; init; }

    public PlannedDay Plan(Guid employeeId, DateOnly date, bool withDrafts)
    {
        var p = People[employeeId];
        var cal = Calendars[(p.CountryCode, p.BranchId)];
        var holiday = cal.Holidays.Contains(date);
        var leave = Leaves[employeeId].Where(l => l.From <= date && l.To >= date).Select(l => l.Name).FirstOrDefault();
        var row = Days.GetValueOrDefault((employeeId, date));
        var isDraft = withDrafts && row is { HasDraft: true };
        if ((withDrafts ? row?.Planned : row?.Published) is { } plan)
            return new PlannedDay(plan.Type, plan.ShiftId is { } id ? Shifts.GetValueOrDefault(id) : null, plan.PostId, PlanOrigin.Roster, isDraft, holiday, leave, row!.Notes);
        var standing = Assignments[employeeId].Where(a => a.Overlaps(date, date)).OrderByDescending(a => a.EffectiveFrom).FirstOrDefault();
        var shift = standing is null ? DefaultShift : Shifts.GetValueOrDefault(standing.ShiftId);
        var rest = holiday || (shift is { WeeklyOffDays.Count: > 0 } ? shift.WeeklyOffDays.Contains(date.DayOfWeek) : cal.WeekendDays.Contains(date.DayOfWeek));
        return new PlannedDay(rest ? RosterDayType.Off : RosterDayType.Work, rest ? null : shift, null, standing is null ? PlanOrigin.Default : PlanOrigin.Assignment, isDraft, holiday, leave, null);
    }

    public IReadOnlyList<RosterBreach> Check(Guid employeeId, DateOnly from, DateOnly to, RosterSettings s, DayOfWeek weekStart, bool withDrafts)
    {
        var days = new List<RosterCheckDay>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (!People[employeeId].EmployedOn(d)) continue;
            var plan = Plan(employeeId, d, withDrafts);
            if (!plan.IsWorking) { days.Add(new(d, null, null, 0, plan.LeaveName is not null)); continue; }
            // Someone on leave does not work a standing shift; a shift rostered on top of leave is a clash.
            if (plan.LeaveName is not null && plan.Origin != PlanOrigin.Roster) { days.Add(new(d, null, null, 0, true)); continue; }
            var (start, end) = plan.Shift!.ScheduleFor(d);
            days.Add(new(d, start, end, plan.Shift.RequiredMinutes, plan.LeaveName is not null));
        }
        return RosterChecks.Check(days, s.ToLimits(weekStart));
    }
}

public sealed record RosterChange(Guid EmployeeId, DateOnly Date, RosterPlan? Plan, string? Notes = null);
public sealed record RosterWarningDto(Guid EmployeeId, string EmployeeName, DateOnly Date, RosterRuleKind Rule, int Actual, int Limit, bool Blocked);
public sealed record RosterResultDto(int Changed, bool Published, IReadOnlyList<RosterWarningDto> Warnings);

public interface IRosterPlanner
{
    Task<RosterWindow> LoadAsync(IQueryable<Employee> employees, DateOnly from, DateOnly to, CancellationToken ct);
    Task<RosterSettings> SettingsForAsync(RosterPerson p, CancellationToken ct);
    Task<DayOfWeek> WeekStartAsync(CancellationToken ct);
    /// <summary>Plans days, checks the working-time rules and publishes at once when the company does not use drafts (or <paramref name="publishNow"/>).</summary>
    Task<RosterResultDto> ApplyAsync(IReadOnlyCollection<RosterChange> changes, RosterSource source, string? overrideReason, bool publishNow, CancellationToken ct);
    /// <summary>Brings attendance already recorded in the period in line with the roster. Days locked for payroll are left alone.</summary>
    Task SyncAttendanceAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly? to, CancellationToken ct);
    Task EnsureNotLockedAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly? to, IReadOnlySet<(Guid, DateOnly)>? only, CancellationToken ct);
    Task NotifyAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly to, CancellationToken ct);
}

public sealed class RosterPlanner(IReadStore db, IRepository<RosterDay> days, IRepository<AttendanceRecord> records, IUnitOfWork uow, IWorkCalendarService calendars,
    ISettingsResolver settings, IAccessService access, IAttendanceCalculator calculator, IUserDirectory users, INotificationService notifications,
    ITenantContext tenant, IClock clock) : IRosterPlanner
{
    private readonly Dictionary<(string, Guid, Guid?, Guid), RosterSettings> _settings = [];

    public async Task<RosterSettings> SettingsForAsync(RosterPerson p, CancellationToken ct)
    {
        var key = (p.CountryCode, p.LegalEntityId, p.BranchId, p.DepartmentId);
        if (!_settings.TryGetValue(key, out var s))
            _settings[key] = s = await settings.GetAsync<RosterSettings>("attendance.roster", new SettingContext(p.CountryCode, p.LegalEntityId, p.BranchId, p.DepartmentId), ct);
        return s;
    }

    public async Task<DayOfWeek> WeekStartAsync(CancellationToken ct) =>
        (DayOfWeek)(((await settings.GetAsync<LocalizationSettings>("localization.general", SettingContext.TenantLevel, ct)).FirstDayOfWeek % 7 + 7) % 7);

    public async Task<RosterWindow> LoadAsync(IQueryable<Employee> employees, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var people = await employees.Where(e => e.HireDate <= to && (e.LastWorkingDate == null || e.LastWorkingDate >= from)).OrderBy(e => e.DisplayName)
            .Select(e => new RosterPerson(e.Id, e.EmployeeNumber, e.DisplayName, e.JobTitle, e.DepartmentId, e.BranchId, e.LegalEntityId, e.CountryCode, e.HireDate, e.LastWorkingDate)).ToListAsync(ct);
        var ids = people.Select(p => p.Id).ToList();
        var rows = await db.Query<RosterDay>().Where(d => ids.Contains(d.EmployeeId) && d.Date >= from && d.Date <= to).ToListAsync(ct);
        var standing = await db.Query<ShiftAssignment>().Where(a => ids.Contains(a.EmployeeId) && a.EffectiveFrom <= to && (a.EffectiveTo == null || a.EffectiveTo >= from)).ToListAsync(ct);
        var leaves = await (from r in db.Query<LeaveRequest>() join t in db.Query<LeaveType>() on r.LeaveTypeId equals t.Id
                            where ids.Contains(r.EmployeeId) && r.Status == WorkflowStatus.Approved && r.StartDate <= to && r.EndDate >= @from
                            select new { r.EmployeeId, r.StartDate, r.EndDate, t.Name }).ToListAsync(ct);
        var shifts = await db.Query<Shift>().ToListAsync(ct);
        var cal = new Dictionary<(string, Guid?), WorkCalendar>();
        foreach (var k in people.Select(p => (p.CountryCode, p.BranchId)).Distinct()) cal[k] = await calendars.GetAsync(k.CountryCode, k.BranchId, from, to, ct);
        return new RosterWindow
        {
            People = people.ToDictionary(p => p.Id), Days = rows.ToDictionary(r => (r.EmployeeId, r.Date)), Assignments = standing.ToLookup(a => a.EmployeeId),
            Leaves = leaves.ToLookup(l => l.EmployeeId, l => (l.StartDate, l.EndDate, l.Name.Resolve("en"))), Calendars = cal, Shifts = shifts.ToDictionary(s => s.Id),
            DefaultShift = shifts.Where(s => s.IsActive).OrderBy(s => s.Code == "GENERAL" ? 0 : 1).ThenBy(s => s.CreatedAt).FirstOrDefault()
        };
    }

    public async Task<RosterResultDto> ApplyAsync(IReadOnlyCollection<RosterChange> changes, RosterSource source, string? overrideReason, bool publishNow, CancellationToken ct)
    {
        if (changes.Count == 0) return new RosterResultDto(0, false, []);
        var ids = changes.Select(c => c.EmployeeId).Distinct().ToList();
        DateOnly from = changes.Min(c => c.Date), to = changes.Max(c => c.Date);
        await EnsureNotLockedAsync(ids, from, to, changes.Select(c => (c.EmployeeId, c.Date)).ToHashSet(), ct);

        // A week either side (and the length of the longest allowed run) so that rules spanning the edges are seen.
        DateOnly checkFrom = from.AddDays(-14), checkTo = to.AddDays(14);
        var people = db.Query<Employee>().Where(e => ids.Contains(e.Id));
        var before = await LoadAsync(people, checkFrom, checkTo, ct);
        var weekStart = await WeekStartAsync(ct);
        changes = changes.Where(c => before.People.TryGetValue(c.EmployeeId, out var p) && p.EmployedOn(c.Date)).ToList();
        if (changes.Count == 0) throw new DomainException("None of these employees is employed on these dates.", "not_employed");
        var shiftIds = changes.Select(c => c.Plan?.ShiftId).OfType<Guid>().Distinct().ToList();
        if (shiftIds.Any(id => !before.Shifts.TryGetValue(id, out var s) || !s.IsActive)) throw new DomainException("Choose an active shift.", "invalid_shift");
        var postIds = changes.Select(c => c.Plan?.PostId).OfType<Guid>().Distinct().ToList();
        if (postIds.Count > 0 && await db.Query<DutyPost>().CountAsync(p => postIds.Contains(p.Id) && p.IsActive, ct) != postIds.Count) throw new DomainException("Choose an active duty post.", "invalid_post");

        var rows = (await days.ListAsync(new AdHocSpecification<RosterDay>(d => ids.Contains(d.EmployeeId) && d.Date >= from && d.Date <= to), ct)).ToDictionary(d => (d.EmployeeId, d.Date));
        var touched = new List<RosterDay>();
        foreach (var c in changes)
        {
            if (!rows.TryGetValue((c.EmployeeId, c.Date), out var row))
            {
                if (c.Plan is null) continue;
                row = RosterDay.Create(tenant.RequireTenantId(), c.EmployeeId, c.Date);
                rows[(c.EmployeeId, c.Date)] = row;
                await days.AddAsync(row, ct);
            }
            row.Draft(c.Plan, source, c.Notes);
            touched.Add(row);
        }
        await uow.SaveChangesAsync(ct);

        var after = await LoadAsync(people, checkFrom, checkTo, ct);
        var warnings = new List<RosterWarningDto>();
        var live = new HashSet<Guid>();
        foreach (var id in changes.Select(c => c.EmployeeId).Distinct())
        {
            var p = after.People[id];
            var cfg = await SettingsForAsync(p, ct);
            if (publishNow || !cfg.RequirePublish) live.Add(id);
            // Only what this change causes: a breach that was already there does not stop an unrelated edit.
            var known = before.Check(id, checkFrom, checkTo, cfg, weekStart, true).ToLookup(b => (b.Rule, b.Date));
            bool NoWorse(RosterBreach b) => known[(b.Rule, b.Date)].Any(k => b.Rule == RosterRuleKind.Rest ? k.Actual <= b.Actual : k.Actual >= b.Actual);
            warnings.AddRange(after.Check(id, checkFrom, checkTo, cfg, weekStart, true).Where(b => !NoWorse(b))
                .Select(b => new RosterWarningDto(id, p.Name, b.Date, b.Rule, b.Actual, b.Limit, cfg.IsBlocking(b.Rule))));
        }
        if (warnings.Any(w => w.Blocked)) await EnsureOverrideAsync(overrideReason, "roster_rules", Describe(warnings.Where(w => w.Blocked)), ct);
        if (!string.IsNullOrWhiteSpace(overrideReason) && warnings.Count > 0)
            foreach (var row in touched.Where(r => warnings.Any(w => w.EmployeeId == r.EmployeeId))) row.Draft(row.Planned, source, overrideReason);

        if (live.Count > 0)
        {
            foreach (var row in touched.Where(r => live.Contains(r.EmployeeId))) row.Publish(clock.UtcNow);
            await uow.SaveChangesAsync(ct);
            await SyncAttendanceAsync(live, from, to, ct);
            await NotifyAsync(live, from, to, ct);
        }
        return new RosterResultDto(touched.Count, touched.All(r => live.Contains(r.EmployeeId)), warnings.OrderBy(w => w.Date).ThenBy(w => w.EmployeeName).ToList());
    }

    internal async Task EnsureOverrideAsync(string? reason, string code, string message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException(message, code);
        await access.EnsurePermissionAsync(Permissions.Attendance.RosterOverride, ct);
    }

    private static string Describe(IEnumerable<RosterWarningDto> blocked)
    {
        var list = blocked.ToList();
        var text = string.Join("; ", list.Take(3).Select(w => $"{w.EmployeeName}, {w.Date:dd MMM}: " + w.Rule switch
        {
            RosterRuleKind.Rest => $"{w.Actual / 60m:0.#} h rest, minimum {w.Limit / 60m:0.#} h",
            RosterRuleKind.WeeklyHours => $"{w.Actual / 60m:0.#} h in the week, maximum {w.Limit / 60m:0.#} h",
            RosterRuleKind.ConsecutiveDays => $"{w.Actual} days in a row, maximum {w.Limit}",
            _ => "on approved leave"
        }));
        return list.Count > 3 ? $"{text}; and {list.Count - 3} more." : text + ".";
    }

    public async Task EnsureNotLockedAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly? to, IReadOnlySet<(Guid, DateOnly)>? only, CancellationToken ct)
    {
        var locked = await db.Query<AttendanceRecord>().Where(r => r.IsLocked && employeeIds.Contains(r.EmployeeId) && r.WorkDate >= from && (to == null || r.WorkDate <= to))
            .Select(r => new { r.EmployeeId, r.WorkDate }).ToListAsync(ct);
        var hit = locked.Where(l => only is null || only.Contains((l.EmployeeId, l.WorkDate))).Select(l => (DateOnly?)l.WorkDate).Max();
        if (hit is { } last) throw new DomainException($"Attendance is locked for payroll up to {last:dd MMM yyyy}. Choose later dates.", "attendance_locked");
    }

    public async Task SyncAttendanceAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly? to, CancellationToken ct)
    {
        var existing = await records.ListAsync(new AdHocSpecification<AttendanceRecord>(r => employeeIds.Contains(r.EmployeeId) && !r.IsLocked && r.WorkDate >= from
            && (to == null || r.WorkDate <= to), false, nameof(AttendanceRecord.Punches)), ct);
        foreach (var r in existing) await calculator.RecalculateAsync(r, ct);
    }

    public async Task NotifyAsync(IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly to, CancellationToken ct)
    {
        // Past days are corrections for attendance; nobody needs an alert about them.
        if (to < clock.TodayIn("UTC").AddDays(-1) || !(await settings.GetAsync<RosterSettings>("attendance.roster", SettingContext.TenantLevel, ct)).NotifyEmployees) return;
        var recipients = (await users.UserIdsByEmployeeAsync(employeeIds, ct)).Values.ToList();
        var data = new Dictionary<string, string> { ["from"] = from.ToString("yyyy-MM-dd"), ["to"] = to.ToString("yyyy-MM-dd") };
        await notifications.NotifyAsync(new NotificationRequest(tenant.RequireTenantId(), recipients, "roster.published", data, "/me/roster"), ct);
    }
}
