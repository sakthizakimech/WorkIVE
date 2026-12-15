using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Features.Integration;
using HCM.Domain.Common;
using HCM.Domain.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Infrastructure.Persistence;

/// <summary>Publishes stored integration events to webhook subscribers (at-least-once; runs every minute).</summary>
public sealed class OutboxProcessor(HcmDbContext db, WebhookDispatcher webhooks, IClock clock, ILogger<OutboxProcessor> logger)
{
    public const int BatchSize = 200;
    public const int MaxAttempts = 10;

    public async Task ProcessAsync(CancellationToken ct)
    {
        var batch = await db.Set<OutboxMessage>().IgnoreQueryFilters()
            .Where(m => m.ProcessedOn == null && m.Attempts < MaxAttempts)
            .OrderBy(m => m.OccurredOn).Take(BatchSize).ToListAsync(ct);
        foreach (var message in batch)
        {
            try
            {
                var type = Type.GetType(message.Type, throwOnError: false);
                if (type is null || JsonSerializer.Deserialize(message.Content, type, ValueConventions.Json) is not IIntegrationEvent evt)
                {
                    message.MarkFailed($"Unknown event type {message.Type}");
                    continue;
                }
                if (message.TenantId is { } tenantId) await webhooks.PublishAsync(tenantId, evt, ct);
                message.MarkProcessed(clock.UtcNow);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox message {MessageId} failed", message.Id);
                message.MarkFailed(ex.Message);
            }
        }
        await db.SaveChangesAsync(ct);
    }
}
