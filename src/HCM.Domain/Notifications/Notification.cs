using HCM.Domain.Common;
using HCM.Domain.Configuration;

namespace HCM.Domain.Notifications;

/// <summary>In-app notification (also the delivery log for other channels).</summary>
public sealed class Notification : TenantEntity, IAggregateRoot, INotAudited
{
    private Notification() { }
    public Guid UserId { get; private set; }
    public string EventCode { get; private set; } = default!;
    public NotificationChannel Channel { get; private set; }
    public string Title { get; private set; } = default!;
    public string Body { get; private set; } = default!;
    public string? Link { get; private set; }
    public bool IsRead { get; private set; }
    public DateTime? ReadAt { get; private set; }
    public bool Delivered { get; private set; }
    public string? DeliveryError { get; private set; }

    public static Notification Create(Guid tenantId, Guid userId, string eventCode, NotificationChannel channel, string title, string body, string? link) =>
        new() { TenantId = tenantId, UserId = userId, EventCode = eventCode, Channel = channel, Title = title.Length > 300 ? title[..300] : title, Body = body, Link = link, Delivered = channel == NotificationChannel.InApp };

    public void MarkRead(DateTime at) { IsRead = true; ReadAt = at; }
    public void MarkDelivered() { Delivered = true; DeliveryError = null; }
    public void MarkFailed(string error) { Delivered = false; DeliveryError = error.Length > 1000 ? error[..1000] : error; }
}

public enum AnnouncementAudienceType { Everyone = 0, LegalEntity = 1, Department = 2, Branch = 3, Country = 4 }

public sealed class Announcement : TenantEntity, IAggregateRoot
{
    private Announcement() { }
    public LocalizedText Title { get; private set; } = new();
    public LocalizedText Body { get; private set; } = new();
    public DateTime PublishAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public AnnouncementAudienceType AudienceType { get; private set; }
    public List<string> AudienceValues { get; private set; } = [];
    public bool IsPinned { get; private set; }
    public bool SendPush { get; private set; }
    public Guid? ImageFileId { get; private set; }

    public static Announcement Create(Guid tenantId, LocalizedText title, LocalizedText body, DateTime publishAt, DateTime? expiresAt,
        AnnouncementAudienceType audience, IEnumerable<string> values, bool pinned, bool push)
    {
        Rule.Ensure(expiresAt is null || expiresAt > publishAt, "invalid_expiry", "Expiry must be after publish time.");
        var a = new Announcement { TenantId = tenantId, Title = title, Body = body, PublishAt = publishAt, ExpiresAt = expiresAt, AudienceType = audience, AudienceValues = values.ToList(), IsPinned = pinned, SendPush = push };
        a.Raise(new AnnouncementCreated(tenantId, a.Id));
        return a;
    }

    public void Update(LocalizedText title, LocalizedText body, DateTime publishAt, DateTime? expiresAt, AnnouncementAudienceType audience, IEnumerable<string> values, bool pinned)
    {
        Rule.Ensure(expiresAt is null || expiresAt > publishAt, "invalid_expiry", "Expiry must be after publish time.");
        Title = title; Body = body; PublishAt = publishAt; ExpiresAt = expiresAt; AudienceType = audience; AudienceValues = values.ToList(); IsPinned = pinned;
    }

    public bool IsLive(DateTime now) => PublishAt <= now && (ExpiresAt is null || ExpiresAt > now);
}

public sealed record AnnouncementCreated(Guid TenantId, Guid AnnouncementId) : DomainEvent;

/// <summary>Web push subscription for a device.</summary>
public sealed class PushSubscription : TenantEntity, IAggregateRoot, INotAudited
{
    private PushSubscription() { }
    public Guid UserId { get; private set; }
    public string Endpoint { get; private set; } = default!;
    public string P256dh { get; private set; } = default!;
    public string Auth { get; private set; } = default!;
    public string? UserAgent { get; private set; }

    public static PushSubscription Create(Guid tenantId, Guid userId, string endpoint, string p256dh, string auth, string? ua) =>
        new() { TenantId = tenantId, UserId = userId, Endpoint = Guard.NotEmpty(endpoint, nameof(endpoint), 2000), P256dh = p256dh, Auth = auth, UserAgent = ua };
}
