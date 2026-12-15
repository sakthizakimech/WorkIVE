using HCM.Domain.Common;

namespace HCM.Domain.Reporting;

public enum ReportVisibility { Private = 0, Shared = 1, Published = 2 }
public enum ExportFormat { Excel = 0, Csv = 1, Pdf = 2 }

/// <summary>
/// No-code report: dataset + definition JSON (columns, filters, grouping, aggregates, calculated fields, pivot, chart).
/// Standard reports are system-level (TenantId null).
/// </summary>
public sealed class ReportDefinition : TenantOptionalEntity, IAggregateRoot
{
    private ReportDefinition() { }
    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string Category { get; private set; } = default!;
    public string DatasetCode { get; private set; } = default!;
    public string DefinitionJson { get; private set; } = "{}";
    public ReportVisibility Visibility { get; private set; }
    public Guid? OwnerUserId { get; private set; }
    public bool IsStandard { get; private set; }
    public List<string> SharedWithGroups { get; private set; } = [];
    public string? Description { get; private set; }

    public static ReportDefinition Create(Guid? tenantId, string code, LocalizedText name, string category, string datasetCode, string definitionJson,
        Guid? ownerUserId, bool isStandard = false, string? description = null) =>
        new()
        {
            TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 100).ToLowerInvariant(), Name = name, Category = category, DatasetCode = datasetCode,
            DefinitionJson = definitionJson, OwnerUserId = ownerUserId, IsStandard = isStandard, Visibility = isStandard ? ReportVisibility.Published : ReportVisibility.Private,
            Description = description
        };

    public void Update(LocalizedText name, string category, string definitionJson, string? description)
    {
        Rule.Ensure(!IsStandard || TenantId is null, "standard_report", "Standard reports cannot be edited; save a copy instead.");
        Name = name; Category = category; DefinitionJson = definitionJson; Description = description;
    }

    public void SetVisibility(ReportVisibility visibility, IEnumerable<string> groups)
    {
        Visibility = visibility;
        SharedWithGroups = groups.ToList();
    }

    public ReportDefinition SaveAs(Guid tenantId, Guid ownerUserId, string newCode, LocalizedText name) =>
        Create(tenantId, newCode, name, Category, DatasetCode, DefinitionJson, ownerUserId, false, Description);
}

/// <summary>Scheduled email delivery of a report.</summary>
public sealed class ReportSubscription : TenantEntity, IAggregateRoot
{
    private ReportSubscription() { }
    public Guid ReportId { get; private set; }
    public Guid OwnerUserId { get; private set; }
    public string CronExpression { get; private set; } = default!;
    public string TimeZone { get; private set; } = "UTC";
    public ExportFormat Format { get; private set; }
    public List<string> Recipients { get; private set; } = [];
    public string? ParametersJson { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime? LastRunAt { get; private set; }
    public string? LastError { get; private set; }

    public static ReportSubscription Create(Guid tenantId, Guid reportId, Guid ownerUserId, string cron, string timeZone, ExportFormat format, IEnumerable<string> recipients, string? parameters)
    {
        var list = recipients.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList();
        Rule.Ensure(list.Count is > 0 and <= 50, "recipients", "Provide between 1 and 50 recipients.");
        Rule.Ensure(cron.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 5, "invalid_cron", "Cron expression must have 5 fields.");
        return new ReportSubscription { TenantId = tenantId, ReportId = reportId, OwnerUserId = ownerUserId, CronExpression = cron, TimeZone = timeZone, Format = format, Recipients = list, ParametersJson = parameters };
    }

    public void RecordRun(DateTime at, string? error) { LastRunAt = at; LastError = error; }
    public void SetActive(bool active) => IsActive = active;
}

public enum ExportJobStatus { Queued = 0, Running = 1, Completed = 2, Failed = 3 }

/// <summary>Background generation of a large export.</summary>
public sealed class ExportJob : TenantEntity, IAggregateRoot
{
    private ExportJob() { }
    public Guid RequestedByUserId { get; private set; }
    public string ReportCode { get; private set; } = default!;
    public ExportFormat Format { get; private set; }
    public string ParametersJson { get; private set; } = "{}";
    public ExportJobStatus Status { get; private set; }
    public Guid? ResultFileId { get; private set; }
    public int? RowCount { get; private set; }
    public string? Error { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public static ExportJob Queue(Guid tenantId, Guid userId, string reportCode, ExportFormat format, string parametersJson) =>
        new() { TenantId = tenantId, RequestedByUserId = userId, ReportCode = reportCode, Format = format, ParametersJson = parametersJson, Status = ExportJobStatus.Queued };

    public void Start() => Status = ExportJobStatus.Running;
    public void Complete(Guid fileId, int rows, DateTime at) { Status = ExportJobStatus.Completed; ResultFileId = fileId; RowCount = rows; CompletedAt = at; Raise(new ExportCompleted(TenantId, Id, RequestedByUserId)); }
    public void Fail(string error, DateTime at) { Status = ExportJobStatus.Failed; Error = error; CompletedAt = at; }
}

public sealed record ExportCompleted(Guid TenantId, Guid JobId, Guid UserId) : DomainEvent;
