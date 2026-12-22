using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Attendance;

// ======================= Board =======================
public sealed record RosterCellDto(DateOnly Date, RosterDayType Type, Guid? ShiftId, Guid? PostId, PlanOrigin Origin, bool IsDraft, bool IsHoliday, string? LeaveName, bool IsLocked,
    string? Notes, IReadOnlyList<RosterBreach> Breaches, bool Employed);
public sealed record RosterRowDto(Guid EmployeeId, string EmployeeNumber, string EmployeeName, string JobTitle, IReadOnlyList<RosterCellDto> Days);
public sealed record StaffingCellDto(DateOnly Date, int Required, int Planned);
public sealed record StaffingRowDto(Guid RuleId, string Name, Guid ShiftId, IReadOnlyList<StaffingCellDto> Days);
public sealed record RosterBoardDto(DateOnly From, DateOnly To, IReadOnlyList<RosterRowDto> Rows, int Total, IReadOnlyList<StaffingRowDto> Staffing, int DraftDays, bool RequirePublish);

/// <summary>The roster grid: every employee in scope (rostered or not) for up to six weeks, with days off, leave, holidays, rule breaches and staffing.</summary>
[RequirePermission(Permissions.Attendance.View), RequireModule(Modules.Attendance)]
public sealed record GetRosterBoardQuery(DateOnly From, DateOnly To, Guid? DepartmentId = null, Guid? BranchId = null, string? Search = null, int Page = 1, int PageSize = 50) : IQuery<RosterBoardDto>;
internal sealed class GetRosterBoardHandler(IReadStore db, IAccessService access, IRosterPlanner planner, IStaffingService staffing) : IRequestHandler<GetRosterBoardQuery, RosterBoardDto>
{
    public async Task<RosterBoardDto> Handle(GetRosterBoardQuery q, CancellationToken ct)
    {
        RosterPeriods.Ensure(q.From, q.To, 42);
        // Drafts are the planner's working copy; everyone else sees what is published.
        var plans = await access.HasPermissionAsync(Permissions.Attendance.RosterManage, ct);
        var employees = db.Query<Employee>().Where(await access.EmployeeFilterAsync(Permissions.Attendance.View, ct))
            .Where(e => e.HireDate <= q.To && (e.LastWorkingDate == null || e.LastWorkingDate >= q.From));
        if (q.DepartmentId is { } dept) employees = employees.Where(e => e.DepartmentId == dept);
        if (q.BranchId is { } branch) employees = employees.Where(e => e.BranchId == branch);
        var inPeriod = employees;
        if (!string.IsNullOrWhiteSpace(q.Search)) employees = employees.Where(e => e.DisplayName.Contains(q.Search) || e.EmployeeNumber.Contains(q.Search));
        var total = await employees.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var pageIds = await employees.OrderBy(e => e.DisplayName).ThenBy(e => e.Id).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size).Select(e => e.Id).ToListAsync(ct);

        DateOnly checkFrom = q.From.AddDays(-14), checkTo = q.To.AddDays(7);
        var window = await planner.LoadAsync(db.Query<Employee>().Where(e => pageIds.Contains(e.Id)), checkFrom, checkTo, ct);
        var weekStart = await planner.WeekStartAsync(ct);
        var locked = (await db.Query<AttendanceRecord>().Where(r => r.IsLocked && pageIds.Contains(r.EmployeeId) && r.WorkDate >= q.From && r.WorkDate <= q.To)
            .Select(r => new { r.EmployeeId, r.WorkDate }).ToListAsync(ct)).Select(r => (r.EmployeeId, r.WorkDate)).ToHashSet();
        var rows = new List<RosterRowDto>();
        var requirePublish = true;
        foreach (var id in pageIds.Where(window.People.ContainsKey))
        {
            var p = window.People[id];
            var cfg = await planner.SettingsForAsync(p, ct);
            requirePublish &= cfg.RequirePublish;
            var breaches = window.Check(id, checkFrom, checkTo, cfg, weekStart, plans).ToLookup(b => b.Date);
            var cells = new List<RosterCellDto>();
            for (var d = q.From; d <= q.To; d = d.AddDays(1))
            {
                var plan = window.Plan(id, d, plans);
                cells.Add(new RosterCellDto(d, plan.Type, plan.Shift?.Id, plan.PostId, plan.Origin, plan.IsDraft, plan.IsHoliday, plan.LeaveName, locked.Contains((id, d)), plan.Notes,
                    breaches[d].ToList(), p.EmployedOn(d)));
            }
            rows.Add(new RosterRowDto(id, p.Number, p.Name, p.JobTitle, cells));
        }
        var drafts = plans ? await db.Query<RosterDay>().CountAsync(d => d.HasDraft && d.Date >= q.From && d.Date <= q.To && inPeriod.Any(e => e.Id == d.EmployeeId), ct) : 0;
        var cover = plans ? await staffing.CoverageAsync(q.From, q.To, q.DepartmentId, q.BranchId, true, ct) : [];
        return new RosterBoardDto(q.From, q.To, rows, total, cover, drafts, requirePublish);
    }
}

internal static class RosterPeriods
{
    public static void Ensure(DateOnly from, DateOnly to, int maxDays)
    {
        if (to < from || to.DayNumber - from.DayNumber >= maxDays) throw new DomainException($"Choose a period of 1 to {maxDays} days.", "invalid_period");
    }
}

public interface IStaffingService
{
    /// <summary>People planned against each staffing rule, day by day. People on leave do not count.</summary>
    Task<IReadOnlyList<StaffingRowDto>> CoverageAsync(DateOnly from, DateOnly to, Guid? departmentId, Guid? branchId, bool withDrafts, CancellationToken ct);
}

public sealed class StaffingService(IReadStore db, IRosterPlanner planner) : IStaffingService
{
    public async Task<IReadOnlyList<StaffingRowDto>> CoverageAsync(DateOnly from, DateOnly to, Guid? departmentId, Guid? branchId, bool withDrafts, CancellationToken ct)
    {
        var rules = await db.Query<StaffingRule>().Where(r => r.IsActive && (departmentId == null || r.DepartmentId == null || r.DepartmentId == departmentId)
            && (branchId == null || r.BranchId == null || r.BranchId == branchId)).OrderBy(r => r.Name).ToListAsync(ct);
        if (rules.Count == 0) return [];
        // The minimum is a fact about the workplace, so everyone there counts, whoever the planner may see by name.
        var departments = rules.Any(r => r.DepartmentId is null) ? null : rules.Select(r => r.DepartmentId).ToList();
        var people = db.Query<Employee>();
        if (departments is not null) people = people.Where(e => departments.Contains(e.DepartmentId));
        var window = await planner.LoadAsync(people, from, to, ct);
        var result = rules.ToDictionary(r => r.Id, _ => new List<StaffingCellDto>());
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var working = window.People.Values.Where(p => p.EmployedOn(d)).Select(p => (Person: p, Plan: window.Plan(p.Id, d, withDrafts)))
                .Where(x => x.Plan.IsWorking && x.Plan.LeaveName is null).ToList();
            foreach (var r in rules)
                result[r.Id].Add(new StaffingCellDto(d, r.AppliesOn(d) ? r.MinimumStaff : 0, working.Count(x => x.Plan.Shift!.Id == r.ShiftId
                    && (r.DepartmentId is null || x.Person.DepartmentId == r.DepartmentId) && (r.BranchId is null || x.Person.BranchId == r.BranchId) && (r.PostId is null || x.Plan.PostId == r.PostId))));
        }
        return rules.Select(r => new StaffingRowDto(r.Id, r.Name, r.ShiftId, result[r.Id])).ToList();
    }
}

// ======================= Planning =======================
public sealed record RosterDayInput(Guid EmployeeId, DateOnly Date, RosterDayType? Type, Guid? ShiftId, Guid? PostId, string? Notes)
{
    public RosterChange ToChange() => new(EmployeeId, Date, Type is { } t ? RosterPlan.Of(t, ShiftId, PostId) : null, Notes);
}

/// <summary>Sets single days: a shift, a day off or on call. No type clears the day, so the standing shift applies again.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record SetRosterDaysCommand(IReadOnlyList<RosterDayInput> Days, string? OverrideReason = null) : ICommand<RosterResultDto>;
public sealed class SetRosterDaysValidator : AbstractValidator<SetRosterDaysCommand>
{
    public SetRosterDaysValidator()
    {
        RuleFor(x => x.Days).NotEmpty().Must(d => d.Count <= 2000).WithMessage("At most 2,000 days at a time.");
        RuleFor(x => x.Days).Must(d => d.Select(x => (x.EmployeeId, x.Date)).Distinct().Count() == d.Count).WithMessage("Each day may be given once per employee.");
        RuleForEach(x => x.Days).ChildRules(d => d.RuleFor(x => x.Notes).MaximumLength(500));
        RuleFor(x => x.OverrideReason).MaximumLength(500);
    }
}
internal sealed class SetRosterDaysHandler(IRosterPlanner planner, RosterScope scope) : IRequestHandler<SetRosterDaysCommand, RosterResultDto>
{
    public async Task<RosterResultDto> Handle(SetRosterDaysCommand c, CancellationToken ct)
    {
        await scope.EnsureAsync(c.Days.Select(d => d.EmployeeId), ct);
        return await planner.ApplyAsync(c.Days.Select(d => d.ToChange()).ToList(), RosterSource.Manual, c.OverrideReason, false, ct);
    }
}

/// <summary>Checks that the planner may roster every one of the employees (one query, however many there are).</summary>
public sealed class RosterScope(IReadStore db, IAccessService access)
{
    public async Task EnsureAsync(IEnumerable<Guid> employeeIds, CancellationToken ct)
    {
        var ids = employeeIds.Distinct().ToList();
        var filter = await access.EmployeeAccessFilterAsync(Permissions.Attendance.RosterManage, ct);
        if (ids.Count == 0 || await db.Query<Employee>().Where(filter).CountAsync(e => ids.Contains(e.Id), ct) != ids.Count) throw new ForbiddenException();
    }

    /// <summary>The chosen employees, or everyone in scope in the department.</summary>
    public async Task<List<Guid>> ResolveAsync(IReadOnlyList<Guid>? employeeIds, Guid? departmentId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (employeeIds is { Count: > 0 })
        {
            await EnsureAsync(employeeIds, ct);
            return employeeIds.Distinct().ToList();
        }
        var filter = await access.EmployeeFilterAsync(Permissions.Attendance.RosterManage, ct);
        return await db.Query<Employee>().Where(filter).Where(e => (departmentId == null || e.DepartmentId == departmentId) && e.HireDate <= to && (e.LastWorkingDate == null || e.LastWorkingDate >= from))
            .OrderBy(e => e.DisplayName).Select(e => e.Id).ToListAsync(ct);
    }
}

/// <summary>Rolls a rotation out over a period. Each next employee starts <c>StaggerDays</c> further into the cycle, so that the group covers every day.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record ApplyRosterPatternCommand(Guid PatternId, IReadOnlyList<Guid> EmployeeIds, DateOnly From, DateOnly To, int StartDay = 1, int StaggerDays = 0, Guid? PostId = null, string? OverrideReason = null) : ICommand<RosterResultDto>;
public sealed class ApplyRosterPatternValidator : AbstractValidator<ApplyRosterPatternCommand>
{
    public ApplyRosterPatternValidator()
    {
        RuleFor(x => x.EmployeeIds).NotEmpty();
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).Must((c, to) => to.DayNumber - c.From.DayNumber < 366).WithMessage("At most one year at a time.");
        RuleFor(x => x).Must(c => (long)c.EmployeeIds.Count * (c.To.DayNumber - c.From.DayNumber + 1) <= 20_000).WithMessage("Too many days at once: choose fewer employees or a shorter period.");
        RuleFor(x => x.StartDay).InclusiveBetween(1, RosterPattern.MaxCycleDays);
        RuleFor(x => x.StaggerDays).InclusiveBetween(0, RosterPattern.MaxCycleDays);
    }
}
internal sealed class ApplyRosterPatternHandler(IReadStore db, IRosterPlanner planner, RosterScope scope) : IRequestHandler<ApplyRosterPatternCommand, RosterResultDto>
{
    public async Task<RosterResultDto> Handle(ApplyRosterPatternCommand c, CancellationToken ct)
    {
        var pattern = await db.Query<RosterPattern>().FirstOrDefaultAsync(p => p.Id == c.PatternId && p.IsActive, ct) ?? throw new NotFoundException("RosterPattern", c.PatternId);
        await scope.EnsureAsync(c.EmployeeIds, ct);
        var changes = new List<RosterChange>();
        foreach (var (id, i) in c.EmployeeIds.Distinct().Select((id, i) => (id, i)))
            for (var d = c.From; d <= c.To; d = d.AddDays(1))
            {
                var plan = pattern.PlanFor(d, c.From, c.StartDay - 1 + i * c.StaggerDays);
                changes.Add(new RosterChange(id, d, plan.Type == RosterDayType.Off ? plan : plan with { PostId = c.PostId }));
            }
        return await planner.ApplyAsync(changes, RosterSource.Pattern, c.OverrideReason, false, ct);
    }
}

/// <summary>Repeats a planned stretch (a week, a fortnight) after itself or on later dates.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record CopyRosterCommand(DateOnly SourceFrom, int Days, DateOnly TargetFrom, int Repeat = 1, Guid? DepartmentId = null, IReadOnlyList<Guid>? EmployeeIds = null, string? OverrideReason = null) : ICommand<RosterResultDto>;
public sealed class CopyRosterValidator : AbstractValidator<CopyRosterCommand>
{
    public CopyRosterValidator()
    {
        RuleFor(x => x.Days).InclusiveBetween(1, 28);
        RuleFor(x => x.Repeat).InclusiveBetween(1, 12);
        RuleFor(x => x.TargetFrom).Must((c, t) => t >= c.SourceFrom.AddDays(c.Days)).WithMessage("The copy must start after the days being copied.");
    }
}
internal sealed class CopyRosterHandler(IReadStore db, IRosterPlanner planner, RosterScope scope) : IRequestHandler<CopyRosterCommand, RosterResultDto>
{
    public async Task<RosterResultDto> Handle(CopyRosterCommand c, CancellationToken ct)
    {
        var last = c.TargetFrom.AddDays(c.Days * c.Repeat - 1);
        var ids = await scope.ResolveAsync(c.EmployeeIds, c.DepartmentId, c.SourceFrom, last, ct);
        var sourceTo = c.SourceFrom.AddDays(c.Days - 1);
        var source = await db.Query<RosterDay>().Where(d => ids.Contains(d.EmployeeId) && d.Date >= c.SourceFrom && d.Date <= sourceTo).ToListAsync(ct);
        var plans = source.Where(d => d.Planned is not null).ToDictionary(d => (d.EmployeeId, d.Date), d => (d.Planned, d.Notes));
        if (plans.Count == 0) throw new DomainException("There is nothing rostered in the days to copy.", "nothing_to_copy");
        var changes = new List<RosterChange>();
        // Only people rostered in the source: the others keep their standing shift. A day left open in the source is left open in the copy.
        foreach (var id in plans.Keys.Select(k => k.EmployeeId).Distinct())
            for (var i = 0; i < c.Days * c.Repeat; i++)
                changes.Add(new RosterChange(id, c.TargetFrom.AddDays(i), plans.GetValueOrDefault((id, c.SourceFrom.AddDays(i % c.Days))).Planned));
        return await planner.ApplyAsync(changes, RosterSource.Copy, c.OverrideReason, false, ct);
    }
}

public sealed record PublishRosterResultDto(int Days, int Employees, IReadOnlyList<string> Shortages);
/// <summary>Makes the drafts of a period the roster employees see, and tells them.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record PublishRosterCommand(DateOnly From, DateOnly To, Guid? DepartmentId = null, IReadOnlyList<Guid>? EmployeeIds = null, string? OverrideReason = null) : ICommand<PublishRosterResultDto>;
internal sealed class PublishRosterHandler(IRepository<RosterDay> repo, RosterScope scope, IRosterPlanner planner, IStaffingService staffing, ISettingsProvider<RosterSettings> settings,
    IAccessService access, IUnitOfWork uow, IClock clock) : IRequestHandler<PublishRosterCommand, PublishRosterResultDto>
{
    public async Task<PublishRosterResultDto> Handle(PublishRosterCommand c, CancellationToken ct)
    {
        RosterPeriods.Ensure(c.From, c.To, 366);
        var ids = await scope.ResolveAsync(c.EmployeeIds, c.DepartmentId, c.From, c.To, ct);
        var drafts = await repo.ListAsync(new AdHocSpecification<RosterDay>(d => d.HasDraft && ids.Contains(d.EmployeeId) && d.Date >= c.From && d.Date <= c.To), ct);
        if (drafts.Count == 0) return new PublishRosterResultDto(0, 0, []);
        var people = drafts.Select(d => d.EmployeeId).Distinct().ToList();
        DateOnly from = drafts.Min(d => d.Date), to = drafts.Max(d => d.Date);
        // Payroll may have locked the days since they were drafted.
        await planner.EnsureNotLockedAsync(people, from, to, drafts.Select(d => (d.EmployeeId, d.Date)).ToHashSet(), ct);

        var mode = (await settings.GetAsync(null, ct)).StaffingRule;
        var shortages = RosterSettings.Is(mode, "Ignore") ? [] : (await staffing.CoverageAsync(from, to, c.DepartmentId, null, true, ct))
            .SelectMany(r => r.Days.Where(d => d.Planned < d.Required).Select(d => $"{r.Name}, {d.Date:dd MMM}: {d.Planned} of {d.Required}")).ToList();
        if (shortages.Count > 0 && RosterSettings.Is(mode, "Block"))
        {
            if (string.IsNullOrWhiteSpace(c.OverrideReason))
                throw new DomainException($"Too few people: {string.Join("; ", shortages.Take(3))}{(shortages.Count > 3 ? $"; and {shortages.Count - 3} more" : "")}.", "roster_staffing");
            await access.EnsurePermissionAsync(Permissions.Attendance.RosterOverride, ct);
        }
        foreach (var d in drafts) d.Publish(clock.UtcNow);
        await uow.SaveChangesAsync(ct);
        await planner.SyncAttendanceAsync(people, from, to, ct);
        await planner.NotifyAsync(people, from, to, ct);
        return new PublishRosterResultDto(drafts.Count, people.Count, shortages.Take(50).ToList());
    }
}

/// <summary>Drops the drafts of a period; the published roster stays as it is.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record DiscardRosterDraftsCommand(DateOnly From, DateOnly To, Guid? DepartmentId = null) : ICommand<int>;
internal sealed class DiscardRosterDraftsHandler(IRepository<RosterDay> repo, RosterScope scope) : IRequestHandler<DiscardRosterDraftsCommand, int>
{
    public async Task<int> Handle(DiscardRosterDraftsCommand c, CancellationToken ct)
    {
        RosterPeriods.Ensure(c.From, c.To, 366);
        var ids = await scope.ResolveAsync(null, c.DepartmentId, c.From, c.To, ct);
        var drafts = await repo.ListAsync(new AdHocSpecification<RosterDay>(d => d.HasDraft && ids.Contains(d.EmployeeId) && d.Date >= c.From && d.Date <= c.To), ct);
        foreach (var d in drafts) d.Discard();
        return drafts.Count;
    }
}

// ======================= Excel =======================
/// <summary>The grid as a spreadsheet: one row per employee, one column per date, shift codes in the cells. The same layout can be imported.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record ExportRosterQuery(DateOnly From, DateOnly To, Guid? DepartmentId = null) : IQuery<FileDto>;
internal sealed class ExportRosterHandler(IReadStore db, IRosterPlanner planner, RosterScope scope, ISpreadsheetService sheets) : IRequestHandler<ExportRosterQuery, FileDto>
{
    public async Task<FileDto> Handle(ExportRosterQuery q, CancellationToken ct)
    {
        RosterPeriods.Ensure(q.From, q.To, 62);
        var ids = await scope.ResolveAsync(null, q.DepartmentId, q.From, q.To, ct);
        var window = await planner.LoadAsync(db.Query<Employee>().Where(e => ids.Contains(e.Id)), q.From, q.To, ct);
        var dates = Enumerable.Range(0, q.To.DayNumber - q.From.DayNumber + 1).Select(q.From.AddDays).ToList();
        var headers = new[] { "EmployeeNumber", "Employee" }.Concat(dates.Select(d => d.ToString("yyyy-MM-dd"))).ToList();
        var rows = window.People.Values.OrderBy(p => p.Name).Select(p => (IReadOnlyList<object?>)new object?[] { p.Number, p.Name }.Concat(dates.Select(d => (object?)Cell(p, d))).ToList());
        return new FileDto(sheets.Export("Roster", headers, rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"roster-{q.From:yyyyMMdd}-{q.To:yyyyMMdd}.xlsx");

        string Cell(RosterPerson p, DateOnly d)
        {
            if (!p.EmployedOn(d)) return "";
            var plan = window.Plan(p.Id, d, true);
            return plan.Type switch { RosterDayType.Off => "OFF", RosterDayType.OnCall => $"ONCALL {plan.Shift?.Code}", _ => plan.Shift?.Code ?? "" };
        }
    }
}

public sealed record ImportRosterResultDto(int Changed, IReadOnlyList<string> Errors, IReadOnlyList<RosterWarningDto> Warnings);
/// <summary>Imports the exported layout. Cells hold a shift code, OFF or "ONCALL code"; empty cells change nothing. Cells equal to the current plan are skipped.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record ImportRosterCommand(Guid FileId, string? OverrideReason = null) : ICommand<ImportRosterResultDto>;
internal sealed class ImportRosterHandler(IReadStore db, IFileStorage storage, ICurrentUser user, ISpreadsheetService sheets, IRosterPlanner planner, RosterScope scope) : IRequestHandler<ImportRosterCommand, ImportRosterResultDto>
{
    public async Task<ImportRosterResultDto> Handle(ImportRosterCommand c, CancellationToken ct)
    {
        var file = await db.Query<Domain.Files.StoredFile>().FirstOrDefaultAsync(f => f.Id == c.FileId && f.UploadedByUserId == user.UserId, ct) ?? throw new NotFoundException("File", c.FileId);
        await using var stream = await storage.OpenAsync(file.StorageKey, ct);
        var rows = sheets.Read(stream, file.FileName);
        var numbers = rows.Select(r => r.GetValueOrDefault("EmployeeNumber")?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).Distinct().ToList();
        var employees = await db.Query<Employee>().Where(e => numbers.Contains(e.EmployeeNumber)).ToDictionaryAsync(e => e.EmployeeNumber, e => e.Id, StringComparer.OrdinalIgnoreCase, ct);
        var shifts = await db.Query<Shift>().Where(s => s.IsActive).ToDictionaryAsync(s => s.Code, s => s.Id, StringComparer.OrdinalIgnoreCase, ct);
        var errors = new List<string>();
        var wanted = new Dictionary<(Guid, DateOnly), RosterPlan>();
        var line = 1;
        foreach (var row in rows)
        {
            line++;
            var number = row.GetValueOrDefault("EmployeeNumber")?.Trim();
            if (string.IsNullOrEmpty(number)) continue;
            if (!employees.TryGetValue(number, out var id)) { errors.Add($"Row {line}: unknown employee {number}."); continue; }
            foreach (var (header, value) in row)
            {
                if (string.IsNullOrWhiteSpace(value) || !DateTime.TryParse(header, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)) continue;
                var text = value.Trim();
                var onCall = text.StartsWith("ONCALL ", StringComparison.OrdinalIgnoreCase);
                var code = onCall ? text[7..].Trim() : text;
                if (string.Equals(text, "OFF", StringComparison.OrdinalIgnoreCase)) wanted[(id, DateOnly.FromDateTime(day))] = new RosterPlan(RosterDayType.Off, null, null);
                else if (shifts.TryGetValue(code, out var shift)) wanted[(id, DateOnly.FromDateTime(day))] = new RosterPlan(onCall ? RosterDayType.OnCall : RosterDayType.Work, shift, null);
                else errors.Add($"Row {line}, {day:yyyy-MM-dd}: unknown shift '{text}'.");
            }
        }
        if (wanted.Count == 0) throw new DomainException(errors.Count > 0 ? string.Join(" ", errors.Take(3)) : "The file has no roster cells. Export the roster to get the layout.", "invalid_file");
        var ids = wanted.Keys.Select(k => k.Item1).Distinct().ToList();
        await scope.EnsureAsync(ids, ct);
        DateOnly from = wanted.Keys.Min(k => k.Item2), to = wanted.Keys.Max(k => k.Item2);
        RosterPeriods.Ensure(from, to, 366);
        var window = await planner.LoadAsync(db.Query<Employee>().Where(e => ids.Contains(e.Id)), from, to, ct);
        var changes = wanted.Where(w => window.People.TryGetValue(w.Key.Item1, out var p) && p.EmployedOn(w.Key.Item2)).Select(w =>
        {
            var current = window.Plan(w.Key.Item1, w.Key.Item2, true);
            var same = current.Type == w.Value.Type && current.Shift?.Id == w.Value.ShiftId;
            return same ? null : new RosterChange(w.Key.Item1, w.Key.Item2, w.Value);
        }).OfType<RosterChange>().ToList();
        var result = await planner.ApplyAsync(changes, RosterSource.Import, c.OverrideReason, false, ct);
        return new ImportRosterResultDto(result.Changed, errors.Take(200).ToList(), result.Warnings);
    }
}

// ======================= Patterns, posts, staffing rules =======================
public sealed record RosterPatternDto(Guid Id, string Code, string Name, List<PatternDay> Days, bool IsActive);
[RequirePermission(Permissions.Attendance.RosterManage, Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record ListRosterPatternsQuery : IQuery<IReadOnlyList<RosterPatternDto>>;
internal sealed class ListRosterPatternsHandler(IReadStore db) : IRequestHandler<ListRosterPatternsQuery, IReadOnlyList<RosterPatternDto>>
{
    public async Task<IReadOnlyList<RosterPatternDto>> Handle(ListRosterPatternsQuery q, CancellationToken ct) =>
        (await db.Query<RosterPattern>().OrderBy(p => p.Code).ToListAsync(ct)).Select(p => new RosterPatternDto(p.Id, p.Code, p.Name, p.Days, p.IsActive)).ToList();
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record SaveRosterPatternCommand(Guid? Id, string Code, string Name, List<PatternDay> Days, bool IsActive = true) : ICommand<Guid>;
internal sealed class SaveRosterPatternHandler(IRepository<RosterPattern> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveRosterPatternCommand, Guid>
{
    public async Task<Guid> Handle(SaveRosterPatternCommand c, CancellationToken ct)
    {
        var shiftIds = c.Days.Select(d => d.ShiftId).OfType<Guid>().Distinct().ToList();
        if (await db.Query<Shift>().CountAsync(s => shiftIds.Contains(s.Id), ct) != shiftIds.Count) throw new DomainException("Choose an active shift.", "invalid_shift");
        if (c.Id is { } id)
        {
            var p = await repo.GetRequiredAsync(id, ct);
            p.Update(c.Name, c.Days, c.IsActive);
            return p.Id;
        }
        var code = c.Code.Trim().ToUpperInvariant();
        if (await repo.AnyAsync(x => x.Code == code, ct)) throw new ConflictException($"Rotation '{code}' already exists.");
        var created = RosterPattern.Create(tenant.RequireTenantId(), code, c.Name, c.Days);
        await repo.AddAsync(created, ct);
        return created.Id;
    }
}

public sealed record DutyPostDto(Guid Id, string Code, string Name, Guid? BranchId, bool IsActive);
[Authenticated, RequireModule(Modules.Attendance)]
public sealed record ListDutyPostsQuery : IQuery<IReadOnlyList<DutyPostDto>>;
internal sealed class ListDutyPostsHandler(IReadStore db) : IRequestHandler<ListDutyPostsQuery, IReadOnlyList<DutyPostDto>>
{
    public async Task<IReadOnlyList<DutyPostDto>> Handle(ListDutyPostsQuery q, CancellationToken ct) =>
        await db.Query<DutyPost>().OrderBy(p => p.Code).Select(p => new DutyPostDto(p.Id, p.Code, p.Name, p.BranchId, p.IsActive)).ToListAsync(ct);
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record SaveDutyPostCommand(Guid? Id, string Code, string Name, Guid? BranchId, bool IsActive = true) : ICommand<Guid>;
internal sealed class SaveDutyPostHandler(IRepository<DutyPost> repo, ITenantContext tenant) : IRequestHandler<SaveDutyPostCommand, Guid>
{
    public async Task<Guid> Handle(SaveDutyPostCommand c, CancellationToken ct)
    {
        DutyPost p;
        if (c.Id is { } id) p = await repo.GetRequiredAsync(id, ct);
        else
        {
            var code = c.Code.Trim().ToUpperInvariant();
            if (await repo.AnyAsync(x => x.Code == code, ct)) throw new ConflictException($"Duty post '{code}' already exists.");
            p = DutyPost.Create(tenant.RequireTenantId(), code, c.Name, c.BranchId);
            await repo.AddAsync(p, ct);
        }
        p.Update(c.Name, c.BranchId, c.IsActive);
        return p.Id;
    }
}

public sealed record StaffingRuleDto(Guid Id, string Name, Guid ShiftId, string? ShiftName, Guid? DepartmentId, Guid? BranchId, Guid? PostId, List<DayOfWeek> DaysOfWeek, int MinimumStaff, bool IsActive);
[RequirePermission(Permissions.Attendance.RosterManage, Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record ListStaffingRulesQuery : IQuery<IReadOnlyList<StaffingRuleDto>>;
internal sealed class ListStaffingRulesHandler(IReadStore db) : IRequestHandler<ListStaffingRulesQuery, IReadOnlyList<StaffingRuleDto>>
{
    public async Task<IReadOnlyList<StaffingRuleDto>> Handle(ListStaffingRulesQuery q, CancellationToken ct)
    {
        var shifts = await db.Query<Shift>().ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return (await db.Query<StaffingRule>().OrderBy(r => r.Name).ToListAsync(ct))
            .Select(r => new StaffingRuleDto(r.Id, r.Name, r.ShiftId, shifts.GetValueOrDefault(r.ShiftId), r.DepartmentId, r.BranchId, r.PostId, r.DaysOfWeek, r.MinimumStaff, r.IsActive)).ToList();
    }
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record SaveStaffingRuleCommand(Guid? Id, string Name, Guid ShiftId, int MinimumStaff, Guid? DepartmentId = null, Guid? BranchId = null, Guid? PostId = null, List<DayOfWeek>? DaysOfWeek = null, bool IsActive = true) : ICommand<Guid>;
internal sealed class SaveStaffingRuleHandler(IRepository<StaffingRule> repo, ITenantContext tenant) : IRequestHandler<SaveStaffingRuleCommand, Guid>
{
    public async Task<Guid> Handle(SaveStaffingRuleCommand c, CancellationToken ct)
    {
        var r = c.Id is { } id ? await repo.GetRequiredAsync(id, ct) : StaffingRule.Create(tenant.RequireTenantId());
        r.Update(c.Name, c.ShiftId, c.DepartmentId, c.BranchId, c.PostId, c.DaysOfWeek, c.MinimumStaff, c.IsActive);
        if (c.Id is null) await repo.AddAsync(r, ct);
        return r.Id;
    }
}

// ======================= Industry templates =======================
public sealed record RosterTemplateDto(string Code, int CycleDays, bool IsInstalled);

/// <summary>Ready-made shifts and rotations per industry. Installing one adds what is missing and never changes what is there.</summary>
internal static class RosterTemplates
{
    internal sealed record ShiftSeed(string Code, string Name, TimeOnly Start, TimeOnly End, int Break, string Color);
    internal sealed record Template(string Code, string Name, ShiftSeed[] Shifts, string Cycle);

    private static ShiftSeed S(string code, string name, int start, int end, int rest, string color) => new(code, name, new TimeOnly(start, 0), new TimeOnly(end, 0), rest, color);

    /// <summary>Cycles are written one letter per day: a letter is the shift at that position (A = first), a dash is a day off.</summary>
    public static readonly IReadOnlyList<Template> All =
    [
        new("SECURITY", "Security: 4 on, 4 off (12 h)", [S("SEC-DAY", "Security day (07:00–19:00)", 7, 19, 60, "#F59E0B"), S("SEC-NIGHT", "Security night (19:00–07:00)", 19, 7, 60, "#4338CA")], "AAAA----BBBB----"),
        new("HOSPITAL", "Hospital: 3 shifts, 6 on, 2 off", [S("HOS-AM", "Morning (07:00–15:00)", 7, 15, 30, "#10B981"), S("HOS-PM", "Evening (15:00–23:00)", 15, 23, 30, "#F97316"), S("HOS-NIGHT", "Night (23:00–07:00)", 23, 7, 30, "#1E3A8A")], "AABBCC--"),
        new("RETAIL", "Retail: opening and closing weeks, 6 on, 1 off", [S("RET-OPEN", "Opening (09:00–18:00)", 9, 18, 60, "#0EA5E9"), S("RET-CLOSE", "Closing (13:00–22:00)", 13, 22, 60, "#DB2777")], "AAAAAA-BBBBBB-"),
        new("FACTORY", "Factory: continental 2-2-3 (8 h)", [S("FAC-A", "Factory morning (06:00–14:00)", 6, 14, 30, "#059669"), S("FAC-B", "Factory afternoon (14:00–22:00)", 14, 22, 30, "#D97706"), S("FAC-C", "Factory night (22:00–06:00)", 22, 6, 30, "#4F46E5")], "AABBCCC--AABBBCC---AAABBCC--"),
    ];
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record ListRosterTemplatesQuery : IQuery<IReadOnlyList<RosterTemplateDto>>;
internal sealed class ListRosterTemplatesHandler(IReadStore db) : IRequestHandler<ListRosterTemplatesQuery, IReadOnlyList<RosterTemplateDto>>
{
    public async Task<IReadOnlyList<RosterTemplateDto>> Handle(ListRosterTemplatesQuery q, CancellationToken ct)
    {
        var codes = await db.Query<RosterPattern>().Select(p => p.Code).ToListAsync(ct);
        return RosterTemplates.All.Select(t => new RosterTemplateDto(t.Code, t.Cycle.Length, codes.Contains(t.Code))).ToList();
    }
}

[RequirePermission(Permissions.Attendance.ShiftManage), RequireModule(Modules.Attendance)]
public sealed record InstallRosterTemplateCommand(string Code) : ICommand<Guid>;
internal sealed class InstallRosterTemplateHandler(IRepository<Shift> shifts, IRepository<RosterPattern> patterns, ITenantContext tenant) : IRequestHandler<InstallRosterTemplateCommand, Guid>
{
    public async Task<Guid> Handle(InstallRosterTemplateCommand c, CancellationToken ct)
    {
        var t = RosterTemplates.All.FirstOrDefault(x => string.Equals(x.Code, c.Code, StringComparison.OrdinalIgnoreCase)) ?? throw new NotFoundException("RosterTemplate", c.Code);
        if (await patterns.AnyAsync(p => p.Code == t.Code, ct)) throw new ConflictException($"Rotation '{t.Code}' already exists.");
        var ids = new List<Guid>();
        foreach (var s in t.Shifts)
        {
            var shift = await shifts.FirstOrDefaultAsync(new AdHocSpecification<Shift>(x => x.Code == s.Code), ct);
            if (shift is null)
            {
                shift = Shift.Create(tenant.RequireTenantId(), s.Code, s.Name, s.Start, s.End, s.Break, 10, 10, []);
                shift.ConfigureThresholds(shift.RequiredMinutes, shift.HalfDayThresholdMinutes, shift.AbsentThresholdMinutes, null, s.Color, true);
                await shifts.AddAsync(shift, ct);
            }
            ids.Add(shift.Id);
        }
        var pattern = RosterPattern.Create(tenant.RequireTenantId(), t.Code, t.Name, t.Cycle.Select(ch => new PatternDay(ch == '-' ? null : ids[ch - 'A'])));
        await patterns.AddAsync(pattern, ct);
        return pattern.Id;
    }
}
