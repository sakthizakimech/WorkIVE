using HCM.Application.Common.Abstractions;
using HCM.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace HCM.Infrastructure.Messaging;

/// <summary>SignalR hub: each connection joins its user group and tenant group. Clients only listen; there are no client-invokable methods.</summary>
[Authorize]
public sealed class NotificationHub : Hub
{
    public static string UserGroup(Guid userId) => $"u:{userId:N}";
    public static string TenantGroup(Guid tenantId) => $"t:{tenantId:N}";

    public override async Task OnConnectedAsync()
    {
        if (Guid.TryParse(Context.User?.FindFirst(HcmClaims.UserId)?.Value, out var userId))
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        if (Guid.TryParse(Context.User?.FindFirst(HcmClaims.TenantId)?.Value, out var tenantId))
            await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId));
        await base.OnConnectedAsync();
    }
}

public sealed class SignalRNotifier(IHubContext<NotificationHub> hub) : IRealtimeNotifier
{
    public Task ToUserAsync(Guid userId, string method, object payload, CancellationToken ct = default) =>
        hub.Clients.Group(NotificationHub.UserGroup(userId)).SendAsync(method, payload, ct);

    public Task ToTenantAsync(Guid tenantId, string method, object payload, CancellationToken ct = default) =>
        hub.Clients.Group(NotificationHub.TenantGroup(tenantId)).SendAsync(method, payload, ct);
}
