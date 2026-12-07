using HCM.Domain.Common;

namespace HCM.Domain.Integration;

/// <summary>Transactional outbox message persisted with the business transaction and dispatched asynchronously.</summary>
public sealed class OutboxMessage : Entity, INotAudited
{
    private OutboxMessage() { }
    public Guid? TenantId { get; private set; }
    public string Type { get; private set; } = default!;
    public string Content { get; private set; } = default!;
    public DateTime OccurredOn { get; private set; }
    public DateTime? ProcessedOn { get; private set; }
    public int Attempts { get; private set; }
    public string? Error { get; private set; }

    public static OutboxMessage Create(Guid? tenantId, string type, string content, DateTime occurredOn) =>
        new() { TenantId = tenantId, Type = type, Content = content, OccurredOn = occurredOn };

    public void MarkProcessed(DateTime at) { ProcessedOn = at; Error = null; }
    public void MarkFailed(string error) { Attempts++; Error = error.Length > 2000 ? error[..2000] : error; }
}

public sealed class WebhookSubscription : TenantEntity, IAggregateRoot
{
    private WebhookSubscription() { }
    public string Name { get; private set; } = default!;
    public string Url { get; private set; } = default!;
    public List<string> Events { get; private set; } = [];
    public string Secret { get; private set; } = default!;
    public bool IsActive { get; private set; } = true;
    public int ConsecutiveFailures { get; private set; }

    public static WebhookSubscription Create(Guid tenantId, string name, string url, IEnumerable<string> events, string secret)
    {
        Rule.Ensure(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps, "https_required", "Webhook URL must be an absolute HTTPS URL.");
        var list = events.Distinct().ToList();
        Rule.Ensure(list.Count > 0, "no_events", "Select at least one event.");
        return new WebhookSubscription { TenantId = tenantId, Name = Guard.NotEmpty(name, nameof(name)), Url = url, Events = list, Secret = secret };
    }

    public void Update(string name, string url, IEnumerable<string> events, bool isActive)
    {
        Rule.Ensure(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps, "https_required", "Webhook URL must be an absolute HTTPS URL.");
        Name = Guard.NotEmpty(name, nameof(name)); Url = url; Events = events.Distinct().ToList(); IsActive = isActive;
        if (isActive) ConsecutiveFailures = 0;
    }

    public void RotateSecret(string secret) => Secret = Guard.NotEmpty(secret, nameof(secret), 500);
    public bool Handles(string eventType) => IsActive && (Events.Contains("*") || Events.Contains(eventType));
    public void RecordSuccess() => ConsecutiveFailures = 0;
    public void RecordFailure(int disableAfter) { ConsecutiveFailures++; if (ConsecutiveFailures >= disableAfter) IsActive = false; }
}

public sealed class WebhookDelivery : TenantEntity, IAggregateRoot, INotAudited
{
    private WebhookDelivery() { }
    public Guid SubscriptionId { get; private set; }
    public string EventType { get; private set; } = default!;
    public string Payload { get; private set; } = default!;
    public int? ResponseStatus { get; private set; }
    public bool Succeeded { get; private set; }
    public int Attempt { get; private set; }
    public DateTime At { get; private set; }
    public string? Error { get; private set; }

    public static WebhookDelivery Record(Guid tenantId, Guid subscriptionId, string eventType, string payload, int? status, bool ok, int attempt, DateTime at, string? error) =>
        new() { TenantId = tenantId, SubscriptionId = subscriptionId, EventType = eventType, Payload = payload, ResponseStatus = status, Succeeded = ok, Attempt = attempt, At = at, Error = error };
}

/// <summary>Stored response for an idempotency key so retried POSTs return the same result.</summary>
public sealed class IdempotencyRecord : Entity, INotAudited
{
    private IdempotencyRecord() { }
    public Guid? TenantId { get; private set; }
    public string Key { get; private set; } = default!;
    public string RequestHash { get; private set; } = default!;
    public int StatusCode { get; private set; }
    public string? ResponseBody { get; private set; }
    public string? ContentType { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    public static IdempotencyRecord Create(Guid? tenantId, string key, string hash, int status, string? body, string? contentType, DateTime expiresAt) =>
        new() { TenantId = tenantId, Key = key, RequestHash = hash, StatusCode = status, ResponseBody = body, ContentType = contentType, ExpiresAt = expiresAt };
}

public enum ImportJobStatus { Pending = 0, Validating = 1, Validated = 2, Importing = 3, Completed = 4, Failed = 5 }

/// <summary>Excel/CSV import with row-level validation results.</summary>
public sealed class ImportJob : TenantEntity, IAggregateRoot
{
    private ImportJob() { }
    public string EntityType { get; private set; } = default!;
    public Guid FileId { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public ImportJobStatus Status { get; private set; }
    public int TotalRows { get; private set; }
    public int SucceededRows { get; private set; }
    public int FailedRows { get; private set; }
    public string ErrorsJson { get; private set; } = "[]";
    public bool DryRun { get; private set; }

    public static ImportJob Create(Guid tenantId, string entityType, Guid fileId, Guid userId, bool dryRun) =>
        new() { TenantId = tenantId, EntityType = entityType, FileId = fileId, RequestedByUserId = userId, DryRun = dryRun, Status = ImportJobStatus.Pending };

    public void Start() => Status = DryRun ? ImportJobStatus.Validating : ImportJobStatus.Importing;
    public void Complete(int total, int ok, int failed, string errorsJson)
    {
        TotalRows = total; SucceededRows = ok; FailedRows = failed; ErrorsJson = errorsJson;
        Status = DryRun ? ImportJobStatus.Validated : ImportJobStatus.Completed;
    }
    public void Fail(string errorsJson) { Status = ImportJobStatus.Failed; ErrorsJson = errorsJson; }
}
