using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Employees;
using HCM.Domain.Notifications;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Notifications;

// ======================= In-app notifications =======================

public sealed record NotificationDto(Guid Id, string EventCode, string Title, string Body, string? Link, bool IsRead, DateTime CreatedAt);
public sealed record NotificationListDto(IReadOnlyList<NotificationDto> Items, int UnreadCount, int TotalCount);

[Authenticated]
public sealed record ListMyNotificationsQuery(bool UnreadOnly = false, int Page = 1, int PageSize = 20) : IQuery<NotificationListDto>;

internal sealed class ListMyNotificationsHandler(IReadStore db, ICurrentUser user) : IRequestHandler<ListMyNotificationsQuery, NotificationListDto>
{
    public async Task<NotificationListDto> Handle(ListMyNotificationsQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var mine = db.Query<Notification>().Where(n => n.UserId == me && n.Channel == NotificationChannel.InApp);
        var unread = await mine.CountAsync(n => !n.IsRead, ct);
        var filtered = q.UnreadOnly ? mine.Where(n => !n.IsRead) : mine;
        var total = await filtered.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var items = await filtered.OrderByDescending(n => n.CreatedAt).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size)
            .Select(n => new NotificationDto(n.Id, n.EventCode, n.Title, n.Body, n.Link, n.IsRead, n.CreatedAt)).ToListAsync(ct);
        return new NotificationListDto(items, unread, total);
    }
}

/// <summary>Marks the given notifications (or all when Ids is empty) as read.</summary>
[Authenticated]
public sealed record MarkNotificationsReadCommand(IReadOnlyList<Guid>? Ids) : ICommand<int>;

internal sealed class MarkNotificationsReadHandler(IReadStore db, ICurrentUser user, IClock clock, IRealtimeNotifier realtime) : IRequestHandler<MarkNotificationsReadCommand, int>
{
    public async Task<int> Handle(MarkNotificationsReadCommand c, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var q = db.Query<Notification>().AsTracking().Where(n => n.UserId == me && !n.IsRead);
        if (c.Ids is { Count: > 0 } ids) q = q.Where(n => ids.Contains(n.Id));
        var list = await q.Take(1000).ToListAsync(ct);
        foreach (var n in list) n.MarkRead(clock.UtcNow);
        await realtime.ToUserAsync(me, "notificationsRead", new { ids = list.Select(n => n.Id) }, ct);
        return list.Count;
    }
}

// ======================= Web push subscriptions =======================

[Authenticated]
public sealed record RegisterPushSubscriptionCommand(string Endpoint, string P256dh, string Auth, string? UserAgent) : ICommand;

public sealed class RegisterPushSubscriptionValidator : AbstractValidator<RegisterPushSubscriptionCommand>
{
    public RegisterPushSubscriptionValidator()
    {
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(2000).Must(e => Uri.TryCreate(e, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            .WithMessage("Push endpoint must be an https URL.");
        RuleFor(x => x.P256dh).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Auth).NotEmpty().MaximumLength(100);
    }
}

internal sealed class RegisterPushSubscriptionHandler(IRepository<PushSubscription> repo, IReadStore db, ICurrentUser user, ITenantContext tenant) : IRequestHandler<RegisterPushSubscriptionCommand>
{
    public async Task Handle(RegisterPushSubscriptionCommand c, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var existing = await db.Query<PushSubscription>().AsTracking().Where(p => p.Endpoint == c.Endpoint).ToListAsync(ct);
        foreach (var e in existing) repo.Remove(e);
        await repo.AddAsync(PushSubscription.Create(tenant.RequireTenantId(), me, c.Endpoint, c.P256dh, c.Auth, c.UserAgent?.Length > 300 ? c.UserAgent[..300] : c.UserAgent), ct);
    }
}

[Authenticated]
public sealed record RemovePushSubscriptionCommand(string Endpoint) : ICommand;

internal sealed class RemovePushSubscriptionHandler(IRepository<PushSubscription> repo, IReadStore db, ICurrentUser user) : IRequestHandler<RemovePushSubscriptionCommand>
{
    public async Task Handle(RemovePushSubscriptionCommand c, CancellationToken ct)
    {
        var me = user.RequireUserId();
        foreach (var s in await db.Query<PushSubscription>().AsTracking().Where(p => p.Endpoint == c.Endpoint && p.UserId == me).ToListAsync(ct)) repo.Remove(s);
    }
}

// ======================= Announcements =======================

public sealed record AnnouncementDto(Guid Id, string Title, string Body, DateTime PublishAt, DateTime? ExpiresAt, bool IsPinned, Guid? ImageFileId);

public sealed record AnnouncementAdminDto(Guid Id, LocalizedText Title, LocalizedText Body, DateTime PublishAt, DateTime? ExpiresAt, AnnouncementAudienceType AudienceType,
    IReadOnlyList<string> AudienceValues, bool IsPinned, bool SendPush, Guid? ImageFileId, bool IsLive, DateTime CreatedAt);

public static class AnnouncementQueries
{
    /// <summary>Live announcements whose audience includes the current user's employee record (or everyone).</summary>
    public static async Task<IReadOnlyList<AnnouncementDto>> VisibleAsync(IReadStore db, ICurrentUser user, DateTime now, CancellationToken ct)
    {
        var live = await db.Query<Announcement>().Where(a => a.PublishAt <= now && (a.ExpiresAt == null || a.ExpiresAt > now))
            .OrderByDescending(a => a.IsPinned).ThenByDescending(a => a.PublishAt).Take(200).ToListAsync(ct);
        var emp = user.EmployeeId is { } id
            ? await db.Query<Employee>().Where(e => e.Id == id).Select(e => new { e.LegalEntityId, e.DepartmentId, e.BranchId, e.CountryCode }).FirstOrDefaultAsync(ct)
            : null;
        bool Matches(Announcement a) => a.AudienceType switch
        {
            AnnouncementAudienceType.Everyone => true,
            _ when emp is null => user.IsTenantAdmin,
            AnnouncementAudienceType.LegalEntity => a.AudienceValues.Contains(emp.LegalEntityId.ToString()),
            AnnouncementAudienceType.Department => a.AudienceValues.Contains(emp.DepartmentId.ToString()),
            AnnouncementAudienceType.Branch => emp.BranchId is { } b && a.AudienceValues.Contains(b.ToString()),
            AnnouncementAudienceType.Country => a.AudienceValues.Contains(emp.CountryCode, StringComparer.OrdinalIgnoreCase),
            _ => false
        };
        return live.Where(Matches).Select(a => new AnnouncementDto(a.Id, a.Title.Resolve(user.Culture), a.Body.Resolve(user.Culture), a.PublishAt, a.ExpiresAt, a.IsPinned, a.ImageFileId)).ToList();
    }

    /// <summary>Employees targeted by an announcement audience.</summary>
    public static IQueryable<Employee> Audience(IReadStore db, AnnouncementAudienceType type, IReadOnlyCollection<string> values)
    {
        var q = db.Query<Employee>().Where(e => e.Status != EmploymentStatus.Terminated);
        var ids = values.Select(v => Guid.TryParse(v, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToList();
        return type switch
        {
            AnnouncementAudienceType.LegalEntity => q.Where(e => ids.Contains(e.LegalEntityId)),
            AnnouncementAudienceType.Department => q.Where(e => ids.Contains(e.DepartmentId)),
            AnnouncementAudienceType.Branch => q.Where(e => e.BranchId != null && ids.Contains(e.BranchId.Value)),
            AnnouncementAudienceType.Country => q.Where(e => values.Contains(e.CountryCode)),
            _ => q
        };
    }
}

[Authenticated]
public sealed record GetAnnouncementFeedQuery : IQuery<IReadOnlyList<AnnouncementDto>>;

internal sealed class GetAnnouncementFeedHandler(IReadStore db, ICurrentUser user, IClock clock) : IRequestHandler<GetAnnouncementFeedQuery, IReadOnlyList<AnnouncementDto>>
{
    public Task<IReadOnlyList<AnnouncementDto>> Handle(GetAnnouncementFeedQuery q, CancellationToken ct) => AnnouncementQueries.VisibleAsync(db, user, clock.UtcNow, ct);
}

[RequirePermission(Permissions.Tenant.Announcements)]
public sealed record ListAnnouncementsQuery(bool IncludeExpired = false, int Page = 1, int PageSize = 25) : IQuery<PagedResult<AnnouncementAdminDto>>;

internal sealed class ListAnnouncementsHandler(IReadStore db, IClock clock) : IRequestHandler<ListAnnouncementsQuery, PagedResult<AnnouncementAdminDto>>
{
    public async Task<PagedResult<AnnouncementAdminDto>> Handle(ListAnnouncementsQuery q, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var query = db.Query<Announcement>();
        if (!q.IncludeExpired) query = query.Where(a => a.ExpiresAt == null || a.ExpiresAt > now);
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var page = await query.OrderByDescending(a => a.PublishAt).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size).ToListAsync(ct);
        var items = page.Select(a => new AnnouncementAdminDto(a.Id, a.Title, a.Body, a.PublishAt, a.ExpiresAt, a.AudienceType, a.AudienceValues, a.IsPinned, a.SendPush,
            a.ImageFileId, a.IsLive(now), a.CreatedAt)).ToList();
        return new PagedResult<AnnouncementAdminDto>(items, total, Math.Max(q.Page, 1), size);
    }
}

[RequirePermission(Permissions.Tenant.Announcements)]
public sealed record SaveAnnouncementCommand(Guid? Id, LocalizedText Title, LocalizedText Body, DateTime PublishAt, DateTime? ExpiresAt,
    AnnouncementAudienceType AudienceType, IReadOnlyList<string> AudienceValues, bool IsPinned, bool SendPush) : ICommand<Guid>;

public sealed class SaveAnnouncementValidator : AbstractValidator<SaveAnnouncementCommand>
{
    public SaveAnnouncementValidator()
    {
        RuleFor(x => x.Title).Must(t => t.Values.Any(v => !string.IsNullOrWhiteSpace(v))).WithMessage("Title is required.");
        RuleFor(x => x.Body).Must(t => t.Values.Any(v => !string.IsNullOrWhiteSpace(v))).WithMessage("Body is required.");
        RuleFor(x => x.Body).Must(t => t.Values.All(v => v.Length <= 20000)).WithMessage("Body is too long.");
        RuleFor(x => x.ExpiresAt).GreaterThan(x => x.PublishAt).When(x => x.ExpiresAt is not null);
        RuleFor(x => x.AudienceValues).NotEmpty().When(x => x.AudienceType != AnnouncementAudienceType.Everyone).WithMessage("Choose at least one audience value.");
    }
}

internal sealed class SaveAnnouncementHandler(IRepository<Announcement> repo, ITenantContext tenant) : IRequestHandler<SaveAnnouncementCommand, Guid>
{
    public async Task<Guid> Handle(SaveAnnouncementCommand c, CancellationToken ct)
    {
        var values = c.AudienceType == AnnouncementAudienceType.Everyone ? [] : c.AudienceValues.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct().ToList();
        if (c.Id is null)
        {
            var a = Announcement.Create(tenant.RequireTenantId(), c.Title, c.Body, c.PublishAt, c.ExpiresAt, c.AudienceType, values, c.IsPinned, c.SendPush);
            await repo.AddAsync(a, ct);
            return a.Id;
        }
        var existing = await repo.GetRequiredAsync(c.Id.Value, ct);
        existing.Update(c.Title, c.Body, c.PublishAt, c.ExpiresAt, c.AudienceType, values, c.IsPinned);
        return existing.Id;
    }
}

[RequirePermission(Permissions.Tenant.Announcements)]
public sealed record DeleteAnnouncementCommand(Guid Id) : ICommand;

internal sealed class DeleteAnnouncementHandler(IRepository<Announcement> repo) : IRequestHandler<DeleteAnnouncementCommand>
{
    public async Task Handle(DeleteAnnouncementCommand c, CancellationToken ct) => repo.Remove(await repo.GetRequiredAsync(c.Id, ct));
}

// ======================= Event → notification handlers =======================

internal sealed class AnnouncementEventHandlers(IReadStore db, IUserDirectory users, INotificationService notifications, IRealtimeNotifier realtime, IBackgroundJobs jobs, IClock clock)
    : INotificationHandler<DomainEventNotification<AnnouncementCreated>>
{
    public async Task Handle(DomainEventNotification<AnnouncementCreated> n, CancellationToken ct)
    {
        var a = await db.Query<Announcement>().FirstOrDefaultAsync(x => x.Id == n.Event.AnnouncementId, ct);
        if (a is null) return;
        if (a.PublishAt > clock.UtcNow)
        {
            // Future-dated: deliver when it goes live.
            jobs.Schedule<AnnouncementDispatcher>(d => d.DispatchAsync(a.TenantId, a.Id, CancellationToken.None), a.PublishAt - clock.UtcNow);
            return;
        }
        await AnnouncementDispatcher.SendAsync(db, users, notifications, realtime, a, ct);
    }
}

/// <summary>Delivers a scheduled announcement once it becomes live (Hangfire).</summary>
public sealed class AnnouncementDispatcher(IReadStore db, IUserDirectory users, INotificationService notifications, IRealtimeNotifier realtime, ITenantContext tenant)
{
    public async Task DispatchAsync(Guid tenantId, Guid announcementId, CancellationToken ct)
    {
        using var _ = tenant.BeginScope(tenantId);
        var a = await db.Query<Announcement>().FirstOrDefaultAsync(x => x.Id == announcementId, ct);
        if (a is null || a.ExpiresAt <= DateTime.UtcNow) return;
        await SendAsync(db, users, notifications, realtime, a, ct);
    }

    internal static async Task SendAsync(IReadStore db, IUserDirectory users, INotificationService notifications, IRealtimeNotifier realtime, Announcement a, CancellationToken ct)
    {
        await realtime.ToTenantAsync(a.TenantId, "announcement", new { a.Id, title = a.Title.Resolve("en") }, ct);
        if (!a.SendPush) return;
        var employeeIds = await AnnouncementQueries.Audience(db, a.AudienceType, a.AudienceValues).Select(e => e.Id).ToListAsync(ct);
        foreach (var chunk in employeeIds.Chunk(500))
        {
            var map = await users.UserIdsByEmployeeAsync(chunk, ct);
            if (map.Count == 0) continue;
            await notifications.NotifyAsync(new NotificationRequest(a.TenantId, map.Values.ToList(), "announcement.published",
                new Dictionary<string, string> { ["title"] = a.Title.Resolve("en"), ["title_ar"] = a.Title.Resolve("ar") }, "/announcements",
                [NotificationChannel.InApp, NotificationChannel.Push]), ct);
        }
    }
}

/// <summary>Turns workflow lifecycle events into notifications for approvers and initiators.</summary>
internal sealed class WorkflowNotificationHandlers(INotificationService notifications, IRealtimeNotifier realtime)
    : INotificationHandler<DomainEventNotification<WorkflowTasksAssigned>>,
      INotificationHandler<DomainEventNotification<WorkflowCompleted>>,
      INotificationHandler<DomainEventNotification<WorkflowReturned>>
{
    public async Task Handle(DomainEventNotification<WorkflowTasksAssigned> n, CancellationToken ct)
    {
        var e = n.Event;
        if (e.AssigneeUserIds.Count == 0) return;
        var data = new Dictionary<string, string> { ["title"] = e.Title, ["type"] = e.SubjectType, ["due"] = e.DueAt?.ToString("yyyy-MM-dd HH:mm") ?? "" };
        await notifications.NotifyAsync(new NotificationRequest(e.TenantId, e.AssigneeUserIds, "workflow.task.assigned", data, $"/approvals/{e.InstanceId}"), ct);
        foreach (var u in e.AssigneeUserIds) await realtime.ToUserAsync(u, "approvalsChanged", new { e.InstanceId }, ct);
    }

    public async Task Handle(DomainEventNotification<WorkflowCompleted> n, CancellationToken ct)
    {
        var e = n.Event;
        var code = e.Outcome switch
        {
            WorkflowStatus.Approved => "workflow.request.approved",
            WorkflowStatus.Rejected => "workflow.request.rejected",
            _ => "workflow.request.closed"
        };
        await notifications.NotifyAsync(new NotificationRequest(e.TenantId, [e.InitiatorUserId], code,
            new Dictionary<string, string> { ["type"] = e.SubjectType, ["outcome"] = e.Outcome.ToString() }, $"/requests/{e.InstanceId}"), ct);
        await realtime.ToUserAsync(e.InitiatorUserId, "requestChanged", new { e.InstanceId, outcome = e.Outcome.ToString() }, ct);
    }

    public Task Handle(DomainEventNotification<WorkflowReturned> n, CancellationToken ct)
    {
        var e = n.Event;
        return notifications.NotifyAsync(new NotificationRequest(e.TenantId, [e.InitiatorUserId], "workflow.request.returned",
            new Dictionary<string, string> { ["type"] = e.SubjectType, ["comment"] = e.Comment }, $"/requests/{e.InstanceId}"), ct);
    }
}
