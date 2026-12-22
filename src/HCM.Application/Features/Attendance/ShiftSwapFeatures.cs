using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Attendance;

// ======================= My roster =======================
public sealed record MyRosterDayDto(DateOnly Date, RosterDayType Type, string? ShiftName, TimeOnly? Start, TimeOnly? End, string? Color, string? PostName, bool IsHoliday, string? LeaveName, bool CanSwap);
public sealed record MyRosterDto(IReadOnlyList<MyRosterDayDto> Days, bool AllowSwaps, int SwapNoticeHours);

/// <summary>The signed-in employee's published roster.</summary>
[Authenticated, RequireModule(Modules.Attendance)]
public sealed record GetMyRosterQuery(DateOnly From, DateOnly To) : IQuery<MyRosterDto>;
internal sealed class GetMyRosterHandler(IReadStore db, ICurrentUser user, IRosterPlanner planner, ShiftSwapService swaps) : IRequestHandler<GetMyRosterQuery, MyRosterDto>
{
    public async Task<MyRosterDto> Handle(GetMyRosterQuery q, CancellationToken ct)
    {
        RosterPeriods.Ensure(q.From, q.To, 62);
        var me = user.RequireEmployeeId();
        var window = await planner.LoadAsync(db.Query<Employee>().Where(e => e.Id == me), q.From, q.To, ct);
        if (!window.People.TryGetValue(me, out var person)) return new MyRosterDto([], false, 0);
        var cfg = await planner.SettingsForAsync(person, ct);
        var posts = await db.Query<DutyPost>().ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var days = new List<MyRosterDayDto>();
        for (var d = q.From; d <= q.To; d = d.AddDays(1))
        {
            if (!person.EmployedOn(d)) continue;
            var p = window.Plan(me, d, false);
            days.Add(new MyRosterDayDto(d, p.Type, p.Shift?.Name, p.Shift?.StartTime, p.Shift?.EndTime, p.Shift?.Color, p.PostId is { } id ? posts.GetValueOrDefault(id) : null, p.IsHoliday, p.LeaveName,
                cfg.AllowSwaps && p.IsWorking && p.LeaveName is null && await swaps.InNoticeAsync(me, d, p.Shift!, cfg, ct)));
        }
        return new MyRosterDto(days, cfg.AllowSwaps, cfg.SwapNoticeHours);
    }
}

// ======================= Swaps =======================
public sealed record SwapSideDto(Guid EmployeeId, string Name, DateOnly Date, string? ShiftName);
public sealed record ShiftSwapDto(Guid Id, ShiftSwapStatus Status, SwapSideDto Requester, Guid? ColleagueId, string? ColleagueName, DateOnly? ReturnDate, string? ReturnShiftName, string? Reason, string? DecisionNote,
    bool IsMine, bool CanAnswer, DateTime CreatedAt);
public sealed record SwapColleagueDto(Guid EmployeeId, string Name, RosterDayType Type, string? ShiftName, bool OnLeave);

public sealed class ShiftSwapService(IReadStore db, IRosterPlanner planner, IAttendanceCalculator calculator, IClock clock)
{
    private string? _tz;

    public async Task<bool> InNoticeAsync(Guid employeeId, DateOnly date, Shift shift, RosterSettings cfg, CancellationToken ct)
    {
        _tz ??= await calculator.EmployeeTimeZoneAsync(employeeId, ct);
        return shift.ScheduleFor(date).Start >= clock.ToLocal(clock.UtcNow, _tz).AddHours(Math.Max(0, cfg.SwapNoticeHours));
    }

    public async Task<RosterWindow> WindowAsync(IEnumerable<Guid> employeeIds, DateOnly date, DateOnly? other, CancellationToken ct)
    {
        var ids = employeeIds.ToList();
        var to = other is { } o && o > date ? o : date;
        var from = other is { } b && b < date ? b : date;
        return await planner.LoadAsync(db.Query<Employee>().Where(e => ids.Contains(e.Id)), from, to, ct);
    }

    /// <summary>What each side works afterwards. Refuses when either plan changed since the request or the colleague is not free.</summary>
    public async Task<IReadOnlyList<RosterChange>> PlanAsync(ShiftSwap s, Guid colleagueId, CancellationToken ct)
    {
        var window = await WindowAsync([s.RequesterId, colleagueId], s.Date, s.ReturnDate, ct);
        if (!window.People.TryGetValue(colleagueId, out var c) || !c.EmployedOn(s.Date) || !window.People.ContainsKey(s.RequesterId)) throw new DomainException("The colleague is not employed on that date.", "swap_not_possible");
        var mine = window.Plan(s.RequesterId, s.Date, false);
        if (!mine.IsWorking) throw new DomainException("There is no shift on that date to give away any more.", "swap_not_possible");
        var theirs = window.Plan(colleagueId, s.Date, false);
        if (theirs.LeaveName is not null) throw new DomainException("The colleague is on leave that day.", "swap_not_possible");
        var note = $"Shift swap {s.Date:yyyy-MM-dd}";
        if (theirs.IsWorking && s.ReturnDate != s.Date) throw new DomainException("The colleague already works that day.", "swap_not_possible");
        var changes = new List<RosterChange> { new(colleagueId, s.Date, new RosterPlan(RosterDayType.Work, mine.Shift!.Id, mine.PostId), note) };
        if (s.ReturnDate is not { } back)
        {
            changes.Add(new(s.RequesterId, s.Date, new RosterPlan(RosterDayType.Off, null, null), note));
            return changes;
        }
        var other = window.Plan(colleagueId, back, false);
        if (!other.IsWorking) throw new DomainException("The colleague has no shift on the return date.", "swap_not_possible");
        var taken = new RosterPlan(RosterDayType.Work, other.Shift!.Id, other.PostId);
        if (back == s.Date)
        {
            changes.Add(new(s.RequesterId, back, taken, note));
            return changes;
        }
        var mineBack = window.Plan(s.RequesterId, back, false);
        if (mineBack.IsWorking || mineBack.LeaveName is not null) throw new DomainException("You already work, or are on leave, on the return date.", "swap_not_possible");
        changes.Add(new(s.RequesterId, s.Date, new RosterPlan(RosterDayType.Off, null, null), note));
        changes.Add(new(s.RequesterId, back, taken, note));
        changes.Add(new(colleagueId, back, new RosterPlan(RosterDayType.Off, null, null), note));
        return changes;
    }

    public async Task<IReadOnlyList<ShiftSwapDto>> ToDtoAsync(IReadOnlyList<ShiftSwap> swaps, Guid? me, Guid? myDepartment, CancellationToken ct)
    {
        if (swaps.Count == 0) return [];
        var ids = swaps.SelectMany(s => new[] { s.RequesterId, s.ColleagueId ?? s.RequesterId }).Distinct().ToList();
        var dates = swaps.SelectMany(s => new[] { s.Date, s.ReturnDate ?? s.Date }).ToList();
        var window = await planner.LoadAsync(db.Query<Employee>().Where(e => ids.Contains(e.Id)), dates.Min(), dates.Max(), ct);
        string? ShiftName(Guid id, DateOnly d) => window.People.ContainsKey(id) ? window.Plan(id, d, false).Shift?.Name : null;
        return swaps.Select(s =>
        {
            var requester = window.People.GetValueOrDefault(s.RequesterId);
            var open = s.Status == ShiftSwapStatus.AwaitingColleague;
            var pending = open || s.Status == ShiftSwapStatus.AwaitingApproval;
            return new ShiftSwapDto(s.Id, s.Status, new SwapSideDto(s.RequesterId, requester?.Name ?? "", s.Date, pending ? ShiftName(s.RequesterId, s.Date) : null), s.ColleagueId,
                s.ColleagueId is { } c ? window.People.GetValueOrDefault(c)?.Name : null, s.ReturnDate, pending && s.ReturnDate is { } r && s.ColleagueId is { } cc ? ShiftName(cc, r) : null, s.Reason, s.DecisionNote,
                s.RequesterId == me, open && me is not null && s.RequesterId != me && (s.ColleagueId == me || (s.ColleagueId is null && requester?.DepartmentId == myDepartment)), s.CreatedAt);
        }).ToList();
    }
}

/// <summary>Colleagues in the same department with what they do that day, to pick someone to swap with.</summary>
[Authenticated, RequireModule(Modules.Attendance)]
public sealed record ListSwapColleaguesQuery(DateOnly Date) : IQuery<IReadOnlyList<SwapColleagueDto>>;
internal sealed class ListSwapColleaguesHandler(IReadStore db, ICurrentUser user, IRosterPlanner planner) : IRequestHandler<ListSwapColleaguesQuery, IReadOnlyList<SwapColleagueDto>>
{
    public async Task<IReadOnlyList<SwapColleagueDto>> Handle(ListSwapColleaguesQuery q, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var dept = await db.Query<Employee>().Where(e => e.Id == me).Select(e => e.DepartmentId).FirstAsync(ct);
        var window = await planner.LoadAsync(db.Query<Employee>().Where(e => e.DepartmentId == dept && e.Id != me && e.Status != EmploymentStatus.Terminated), q.Date, q.Date, ct);
        // Only that a colleague is unavailable is shared, not the kind of leave.
        return window.People.Values.OrderBy(p => p.Name).Select(p => (p, d: window.Plan(p.Id, q.Date, false))).Select(x => new SwapColleagueDto(x.p.Id, x.p.Name, x.d.Type, x.d.Shift?.Name, x.d.LeaveName is not null)).ToList();
    }
}

/// <summary>Swaps I asked for, swaps sent to me, and shifts offered to my department.</summary>
[Authenticated, RequireModule(Modules.Attendance)]
public sealed record ListMySwapsQuery : IQuery<IReadOnlyList<ShiftSwapDto>>;
internal sealed class ListMySwapsHandler(IReadStore db, ICurrentUser user, ShiftSwapService service, IClock clock) : IRequestHandler<ListMySwapsQuery, IReadOnlyList<ShiftSwapDto>>
{
    public async Task<IReadOnlyList<ShiftSwapDto>> Handle(ListMySwapsQuery q, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var dept = await db.Query<Employee>().Where(e => e.Id == me).Select(e => e.DepartmentId).FirstAsync(ct);
        var today = clock.TodayIn("UTC").AddDays(-1);
        var swaps = await db.Query<ShiftSwap>().Where(s => s.RequesterId == me || s.ColleagueId == me || (s.ColleagueId == null && s.Status == ShiftSwapStatus.AwaitingColleague && s.Date >= today
                && db.Query<Employee>().Any(e => e.Id == s.RequesterId && e.DepartmentId == dept)))
            .OrderByDescending(s => s.CreatedAt).Take(50).ToListAsync(ct);
        return await service.ToDtoAsync(swaps, me, dept, ct);
    }
}

[Authenticated, RequireModule(Modules.Attendance)]
public sealed record RequestSwapCommand(DateOnly Date, Guid? ColleagueId = null, DateOnly? ReturnDate = null, string? Reason = null) : ICommand<Guid>;
public sealed class RequestSwapValidator : AbstractValidator<RequestSwapCommand> { public RequestSwapValidator() => RuleFor(x => x.Reason).MaximumLength(500); }
internal sealed class RequestSwapHandler(IRepository<ShiftSwap> repo, IReadStore db, ICurrentUser user, ITenantContext tenant, IRosterPlanner planner, ShiftSwapService service,
    IUserDirectory users, INotificationService notifications) : IRequestHandler<RequestSwapCommand, Guid>
{
    public async Task<Guid> Handle(RequestSwapCommand c, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var window = await service.WindowAsync([me], c.Date, null, ct);
        if (!window.People.TryGetValue(me, out var person)) throw new DomainException("There is no shift on that date.", "swap_not_possible");
        var cfg = await planner.SettingsForAsync(person, ct);
        if (!cfg.AllowSwaps) throw new DomainException("Shift swaps are switched off.", "swaps_disabled");
        var plan = window.Plan(me, c.Date, false);
        if (!plan.IsWorking || plan.LeaveName is not null) throw new DomainException("There is no shift on that date.", "swap_not_possible");
        if (!await service.InNoticeAsync(me, c.Date, plan.Shift!, cfg, ct)) throw new DomainException($"Ask at least {cfg.SwapNoticeHours} hours before the shift.", "swap_too_late");
        if (await repo.AnyAsync(s => s.RequesterId == me && s.Date == c.Date && (s.Status == ShiftSwapStatus.AwaitingColleague || s.Status == ShiftSwapStatus.AwaitingApproval), ct))
            throw new ConflictException("You already asked for a swap of this shift.");
        var swap = ShiftSwap.Request(tenant.RequireTenantId(), me, c.Date, c.ColleagueId, c.ReturnDate, c.Reason);
        if (c.ColleagueId is { } colleague)
        {
            if (!await db.Query<Employee>().AnyAsync(e => e.Id == colleague && e.DepartmentId == person.DepartmentId, ct)) throw new DomainException("Choose a colleague from your department.", "swap_not_possible");
            await service.PlanAsync(swap, colleague, ct);
        }
        await repo.AddAsync(swap, ct);
        if (c.ColleagueId is { } to && await users.FindByEmployeeAsync(to, ct) is { } u)
            await notifications.NotifyAsync(new NotificationRequest(tenant.RequireTenantId(), [u.UserId], "roster.swap.requested",
                new Dictionary<string, string> { ["employee"] = person.Name, ["date"] = c.Date.ToString("yyyy-MM-dd") }, "/me/roster"), ct);
        return swap.Id;
    }
}

/// <summary>The colleague takes the shift or declines. When no approval is needed the roster changes at once.</summary>
[Authenticated, RequireModule(Modules.Attendance)]
public sealed record AnswerSwapCommand(Guid SwapId, bool Accept) : ICommand;
internal sealed class AnswerSwapHandler(IRepository<ShiftSwap> repo, IReadStore db, ICurrentUser user, IRosterPlanner planner, ShiftSwapService service, SwapNotifier notify) : IRequestHandler<AnswerSwapCommand>
{
    public async Task Handle(AnswerSwapCommand c, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var swap = await repo.GetRequiredAsync(c.SwapId, ct);
        if (!c.Accept) { swap.Decline(me); await notify.RequesterAsync(swap, ct); return; }
        var both = await service.WindowAsync([me, swap.RequesterId], swap.Date, null, ct);
        if (!both.People.TryGetValue(swap.RequesterId, out var requester) || !both.People.TryGetValue(me, out var mine) || mine.DepartmentId != requester.DepartmentId) throw new ForbiddenException();
        var cfg = await planner.SettingsForAsync(requester, ct);
        var shift = both.Plan(swap.RequesterId, swap.Date, false).Shift;
        if (shift is null || !await service.InNoticeAsync(swap.RequesterId, swap.Date, shift, cfg, ct)) throw new DomainException($"Swaps close {cfg.SwapNoticeHours} hours before the shift.", "swap_too_late");
        var changes = await service.PlanAsync(swap, me, ct);
        swap.Accept(me, cfg.SwapNeedsApproval);
        if (swap.Status == ShiftSwapStatus.Approved) await planner.ApplyAsync(changes, RosterSource.Swap, null, true, ct);
        else await notify.ApproversAsync(swap, ct);
        await notify.RequesterAsync(swap, ct);
    }
}

[Authenticated, RequireModule(Modules.Attendance)]
public sealed record CancelSwapCommand(Guid SwapId) : ICommand;
internal sealed class CancelSwapHandler(IRepository<ShiftSwap> repo, ICurrentUser user) : IRequestHandler<CancelSwapCommand>
{
    public async Task Handle(CancelSwapCommand c, CancellationToken ct)
    {
        var swap = await repo.GetRequiredAsync(c.SwapId, ct);
        if (swap.RequesterId != user.RequireEmployeeId()) throw new ForbiddenException();
        swap.Cancel();
    }
}

/// <summary>Swaps both colleagues agreed on, waiting for the planner.</summary>
[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record ListSwapsToApproveQuery : IQuery<IReadOnlyList<ShiftSwapDto>>;
internal sealed class ListSwapsToApproveHandler(IReadStore db, IAccessService access, ShiftSwapService service) : IRequestHandler<ListSwapsToApproveQuery, IReadOnlyList<ShiftSwapDto>>
{
    public async Task<IReadOnlyList<ShiftSwapDto>> Handle(ListSwapsToApproveQuery q, CancellationToken ct)
    {
        var ids = await access.ScopedEmployeeIdsAsync(Permissions.Attendance.RosterManage, ct);
        var swaps = await db.Query<ShiftSwap>().Where(s => s.Status == ShiftSwapStatus.AwaitingApproval && ids.Contains(s.RequesterId)).OrderBy(s => s.Date).Take(200).ToListAsync(ct);
        return await service.ToDtoAsync(swaps, null, null, ct);
    }
}

[RequirePermission(Permissions.Attendance.RosterManage), RequireModule(Modules.Attendance)]
public sealed record DecideSwapCommand(Guid SwapId, bool Approve, string? Note = null, string? OverrideReason = null) : ICommand;
internal sealed class DecideSwapHandler(IRepository<ShiftSwap> repo, ICurrentUser user, IRosterPlanner planner, RosterScope scope, ShiftSwapService service, SwapNotifier notify) : IRequestHandler<DecideSwapCommand>
{
    public async Task Handle(DecideSwapCommand c, CancellationToken ct)
    {
        var swap = await repo.GetRequiredAsync(c.SwapId, ct);
        if (user.EmployeeId is { } me && (me == swap.RequesterId || me == swap.ColleagueId)) throw new ForbiddenException("Someone else has to approve your own swap.");
        await scope.EnsureAsync([swap.RequesterId, swap.ColleagueId ?? swap.RequesterId], ct);
        swap.Decide(c.Approve, c.Note);
        if (c.Approve) await planner.ApplyAsync(await service.PlanAsync(swap, swap.ColleagueId!.Value, ct), RosterSource.Swap, c.OverrideReason, true, ct);
        await notify.RequesterAsync(swap, ct);
    }
}

public sealed class SwapNotifier(IUserDirectory users, IReadStore db, INotificationService notifications)
{
    public async Task RequesterAsync(ShiftSwap s, CancellationToken ct)
    {
        if (await users.FindByEmployeeAsync(s.RequesterId, ct) is not { } u) return;
        await notifications.NotifyAsync(new NotificationRequest(s.TenantId, [u.UserId], s.Status switch
        {
            ShiftSwapStatus.Approved => "roster.swap.approved", ShiftSwapStatus.AwaitingApproval => "roster.swap.accepted", _ => "roster.swap.refused"
        }, new Dictionary<string, string> { ["date"] = s.Date.ToString("yyyy-MM-dd") }, "/me/roster"), ct);
    }

    /// <summary>Tells the people in groups that may roster (at most 50; a swap also shows on the roster page).</summary>
    public async Task ApproversAsync(ShiftSwap s, CancellationToken ct)
    {
        var approvers = await db.Query<UserGroupMember>().Where(m => db.Query<UserGroup>().Any(g => g.Id == m.UserGroupId && g.Permissions.Any(p => p.PermissionCode == Permissions.Attendance.RosterManage)))
            .Select(m => m.UserId).Distinct().Take(50).ToListAsync(ct);
        await notifications.NotifyAsync(new NotificationRequest(s.TenantId, approvers, "roster.swap.approval", new Dictionary<string, string> { ["date"] = s.Date.ToString("yyyy-MM-dd") }, "/attendance/roster"), ct);
    }
}
