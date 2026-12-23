using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Domain.Common;
using HCM.Domain.Integration;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Integration;

public sealed record WebhookResponse(int? StatusCode, bool Succeeded, string? Error);

/// <summary>Signs and POSTs a payload (Infrastructure: HttpClient with SSRF guard and HMAC signature).</summary>
public interface IWebhookSender
{
    Task<WebhookResponse> SendAsync(string url, string secret, string eventType, string deliveryId, string payload, CancellationToken ct);
}

/// <summary>Public event names derived from integration event types: EmployeeHired → employee.hired.</summary>
public static partial class WebhookEvents
{
    public static readonly IReadOnlyDictionary<string, Type> Catalog = typeof(IIntegrationEvent).Assembly.GetTypes()
        .Where(t => typeof(IIntegrationEvent).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
        .Where(t => !t.Namespace!.EndsWith(".Tenancy", StringComparison.Ordinal)) // platform billing events are not exposed to tenants
        .ToDictionary(NameOf, t => t);

    public static string NameOf(Type t)
    {
        var words = Words().Matches(t.Name).Select(m => m.Value.ToLowerInvariant()).ToList();
        return words.Count == 1 ? words[0] : $"{words[0]}.{string.Join('_', words.Skip(1))}";
    }

    [GeneratedRegex("[A-Z][a-z0-9]*")]
    private static partial Regex Words();
}

public sealed record WebhookSubscriptionDto(Guid Id, string Name, string Url, IReadOnlyList<string> Events, bool IsActive, int ConsecutiveFailures, DateTime CreatedAt,
    DateTime? LastDeliveryAt, bool? LastDeliverySucceeded);
public sealed record WebhookDeliveryDto(Guid Id, string EventType, int? ResponseStatus, bool Succeeded, int Attempt, DateTime At, string? Error, string Payload);
public sealed record WebhookSecretDto(Guid Id, string Secret);

[RequirePermission(Permissions.Tenant.Webhooks), RequireModule(Modules.Api)]
public sealed record ListWebhookEventsQuery : IQuery<IReadOnlyList<string>>;

internal sealed class ListWebhookEventsHandler : IRequestHandler<ListWebhookEventsQuery, IReadOnlyList<string>>
{
    public Task<IReadOnlyList<string>> Handle(ListWebhookEventsQuery q, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>(WebhookEvents.Catalog.Keys.Order().Prepend("*").ToList());
}

[RequirePermission(Permissions.Tenant.Webhooks), RequireModule(Modules.Api)]
public sealed record ListWebhooksQuery : IQuery<IReadOnlyList<WebhookSubscriptionDto>>;

internal sealed class ListWebhooksHandler(IReadStore db) : IRequestHandler<ListWebhooksQuery, IReadOnlyList<WebhookSubscriptionDto>>
{
    public async Task<IReadOnlyList<WebhookSubscriptionDto>> Handle(ListWebhooksQuery q, CancellationToken ct)
    {
        var subs = await db.Query<WebhookSubscription>().OrderBy(s => s.Name).ToListAsync(ct);
        var ids = subs.Select(s => s.Id).ToList();
        var recent = await db.Query<WebhookDelivery>().Where(d => ids.Contains(d.SubscriptionId))
            .GroupBy(d => d.SubscriptionId).Select(g => new { SubscriptionId = g.Key, At = g.Max(d => d.At) }).ToListAsync(ct);
        var lastAts = recent.Select(r => r.At).ToList();
        var outcomes = await db.Query<WebhookDelivery>().Where(d => ids.Contains(d.SubscriptionId) && lastAts.Contains(d.At))
            .Select(d => new { d.SubscriptionId, d.At, d.Succeeded }).ToListAsync(ct);
        return subs.Select(s =>
        {
            var l = recent.FirstOrDefault(x => x.SubscriptionId == s.Id);
            var ok = l is null ? null : outcomes.FirstOrDefault(o => o.SubscriptionId == s.Id && o.At == l.At)?.Succeeded;
            return new WebhookSubscriptionDto(s.Id, s.Name, s.Url, s.Events, s.IsActive, s.ConsecutiveFailures, s.CreatedAt, l?.At, ok);
        }).ToList();
    }
}

[RequirePermission(Permissions.Tenant.Webhooks), RequireModule(Modules.Api)]
public sealed record SaveWebhookCommand(Guid? Id, string Name, string Url, IReadOnlyList<string> Events, bool IsActive) : ICommand<WebhookSecretDto?>;

public sealed class SaveWebhookValidator : AbstractValidator<SaveWebhookCommand>
{
    public SaveWebhookValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Url).NotEmpty().MaximumLength(2000).Must(u => Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme == Uri.UriSchemeHttps && !x.IsLoopback)
            .WithMessage("Webhook URL must be a public HTTPS URL.");
        RuleFor(x => x.Events).NotEmpty();
        RuleForEach(x => x.Events).Must(e => e == "*" || WebhookEvents.Catalog.ContainsKey(e)).WithMessage("Unknown event '{PropertyValue}'.");
    }
}

internal sealed class SaveWebhookHandler(IRepository<WebhookSubscription> repo, ITenantContext tenant, IFieldEncryptor encryptor) : IRequestHandler<SaveWebhookCommand, WebhookSecretDto?>
{
    public async Task<WebhookSecretDto?> Handle(SaveWebhookCommand c, CancellationToken ct)
    {
        if (c.Id is { } id)
        {
            var existing = await repo.GetRequiredAsync(id, ct);
            existing.Update(c.Name.Trim(), c.Url.Trim(), c.Events, c.IsActive);
            return null;
        }
        var secret = WebhookSecrets.New();
        var sub = WebhookSubscription.Create(tenant.RequireTenantId(), c.Name.Trim(), c.Url.Trim(), c.Events, encryptor.Encrypt(secret));
        await repo.AddAsync(sub, ct);
        return new WebhookSecretDto(sub.Id, secret); // shown once
    }
}

internal static class WebhookSecrets
{
    public static string New() => "whsec_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
}

[RequirePermission(Permissions.Tenant.Webhooks), RequireModule(Modules.Api)]
public sealed record RotateWebhookSecretCommand(Guid Id) : ICommand<WebhookSecretDto>;

internal sealed class RotateWebhookSecretHandler(IRepository<WebhookSubscription> repo, IFieldEncryptor encryptor) : IRequestHandler<RotateWebhookSecretCommand, WebhookSecretDto>
{
    public async Task<WebhookSecretDto> Handle(RotateWebhookSecretCommand c, CancellationToken ct)
    {
        var sub = await repo.GetRequiredAsync(c.Id, ct);
        var secret = WebhookSecrets.New();
        sub.RotateSecret(encryptor.Encrypt(secret));
        return new WebhookSecretDto(sub.Id, secret);
    }
}

[RequirePermission(Permissions.Tenant.Webhooks), RequireModule(Modules.Api)]
public sealed record DeleteWebhookCommand(Guid Id) : ICommand;

internal sealed class DeleteWebhookHandler(IRepository<WebhookSubscription> repo) : IRequestHandler<DeleteWebhookCommand>
{
    public async Task Handle(DeleteWebhookCommand c, CancellationToken ct) => repo.Remove(await repo.GetRequiredAsync(c.Id, ct));
}

[RequirePermission(Permissions.Tenant.Webhooks), RequireModule(Modules.Api)]
public sealed record ListWebhookDeliveriesQuery(Guid SubscriptionId, bool FailedOnly = false, int Page = 1, int PageSize = 25) : IQuery<PagedResult<WebhookDeliveryDto>>;

internal sealed class ListWebhookDeliveriesHandler(IReadStore db) : IRequestHandler<ListWebhookDeliveriesQuery, PagedResult<WebhookDeliveryDto>>
{
    public async Task<PagedResult<WebhookDeliveryDto>> Handle(ListWebhookDeliveriesQuery q, CancellationToken ct)
    {
        var d = db.Query<WebhookDelivery>().Where(x => x.SubscriptionId == q.SubscriptionId);
        if (q.FailedOnly) d = d.Where(x => !x.Succeeded);
        var total = await d.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var items = await d.OrderByDescending(x => x.At).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size)
            .Select(x => new WebhookDeliveryDto(x.Id, x.EventType, x.ResponseStatus, x.Succeeded, x.Attempt, x.At, x.Error, x.Payload)).ToListAsync(ct);
        return new PagedResult<WebhookDeliveryDto>(items, total, Math.Max(q.Page, 1), size);
    }
}

/// <summary>Sends a "ping" event synchronously so admins can verify the endpoint.</summary>
[RequirePermission(Permissions.Tenant.Webhooks), RequireModule(Modules.Api)]
public sealed record TestWebhookCommand(Guid Id) : ICommand<WebhookResponse>;

internal sealed class TestWebhookHandler(IReadStore db, WebhookDispatcher dispatcher) : IRequestHandler<TestWebhookCommand, WebhookResponse>
{
    public async Task<WebhookResponse> Handle(TestWebhookCommand c, CancellationToken ct)
    {
        var sub = await db.Query<WebhookSubscription>().FirstOrDefaultAsync(s => s.Id == c.Id, ct) ?? throw new NotFoundException("WebhookSubscription", c.Id);
        return await dispatcher.DeliverAsync(sub.TenantId, sub.Id, "ping", JsonSerializer.Serialize(new { message = "pong", subscriptionId = sub.Id }), 1, ct);
    }
}

/// <summary>
/// Fans integration events (from the outbox processor) out to matching subscriptions. Each delivery runs as its own
/// background job with exponential back-off retries; endpoints that keep failing are disabled automatically.
/// </summary>
public sealed class WebhookDispatcher(IReadStore db, IRepository<WebhookSubscription> subs, IRepository<WebhookDelivery> deliveries, IWebhookSender sender, IFieldEncryptor encryptor,
    IBackgroundJobs jobs, ITenantContext tenant, IUnitOfWork uow, IClock clock, ILogger<WebhookDispatcher> logger)
{
    public const int MaxAttempts = 6;
    public const int DisableAfterFailures = 20;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(), new HCM.Application.Common.Models.UtcDateTimeConverter() } };

    /// <summary>Called for each integration event; enqueues one delivery per matching subscription.</summary>
    public async Task PublishAsync(Guid tenantId, IIntegrationEvent evt, CancellationToken ct)
    {
        var name = WebhookEvents.NameOf(evt.GetType());
        if (!WebhookEvents.Catalog.ContainsKey(name)) return;
        using var _ = tenant.BeginScope(tenantId);
        var targets = await db.Query<WebhookSubscription>().Where(s => s.IsActive).ToListAsync(ct);
        var payload = JsonSerializer.Serialize(new { id = Guid.NewGuid(), type = name, occurredAt = clock.UtcNow, tenantId, data = (object)evt }, Json);
        foreach (var s in targets.Where(s => s.Handles(name)))
        {
            var subscriptionId = s.Id;
            jobs.Enqueue<WebhookDispatcher>(d => d.DeliverAsync(tenantId, subscriptionId, name, payload, 1, CancellationToken.None));
        }
    }

    public async Task<WebhookResponse> DeliverAsync(Guid tenantId, Guid subscriptionId, string eventType, string payload, int attempt, CancellationToken ct)
    {
        using var _ = tenant.BeginScope(tenantId);
        var sub = await subs.GetByIdAsync(subscriptionId, ct);
        var isPing = eventType == "ping";
        if (sub is null || (!sub.IsActive && !isPing)) return new WebhookResponse(null, false, "Subscription inactive.");
        WebhookResponse response;
        try
        {
            response = await sender.SendAsync(sub.Url, encryptor.Decrypt(sub.Secret), eventType, $"{subscriptionId:N}-{attempt}", payload, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            response = new WebhookResponse(null, false, ex.Message);
        }
        await deliveries.AddAsync(WebhookDelivery.Record(tenantId, sub.Id, eventType, payload, response.StatusCode, response.Succeeded, attempt, clock.UtcNow, response.Error), ct);
        if (!isPing)
        {
            if (response.Succeeded) sub.RecordSuccess();
            else
            {
                sub.RecordFailure(DisableAfterFailures);
                if (attempt < MaxAttempts && sub.IsActive)
                {
                    var delay = TimeSpan.FromMinutes(Math.Pow(2, attempt)); // 2, 4, 8, 16, 32 minutes
                    jobs.Schedule<WebhookDispatcher>(d => d.DeliverAsync(tenantId, subscriptionId, eventType, payload, attempt + 1, CancellationToken.None), delay);
                }
                else logger.LogWarning("Webhook {SubscriptionId} gave up on {Event} after {Attempts} attempts", subscriptionId, eventType, attempt);
            }
        }
        await uow.SaveChangesAsync(ct);
        return response;
    }
}
