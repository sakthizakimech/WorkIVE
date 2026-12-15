using HCM.Domain.Common;
using HCM.Domain.Workflow;

namespace HCM.Domain.Requests;

/// <summary>Tenant-defined request type (custom form + workflow), e.g. "Business card", "Salary certificate".</summary>
public sealed class RequestType : TenantEntity, IAggregateRoot
{
    private RequestType() { }
    public string Code { get; private set; } = default!;
    public LocalizedText Name { get; private set; } = new();
    public string Icon { get; private set; } = "pi pi-file";
    public string Category { get; private set; } = "general";
    /// <summary>Form-builder schema rendered by the dynamic form.</summary>
    public string FormSchemaJson { get; private set; } = "{}";
    public bool IsActive { get; private set; } = true;

    public static RequestType Create(Guid tenantId, string code, LocalizedText name, string category, string formSchemaJson, string icon = "pi pi-file") =>
        new() { TenantId = tenantId, Code = Guard.NotEmpty(code, nameof(code), 50).ToUpperInvariant(), Name = name, Category = category, FormSchemaJson = formSchemaJson, Icon = icon };

    public void Update(LocalizedText name, string category, string icon, string formSchemaJson, bool isActive)
    {
        Name = name; Category = category; Icon = icon; FormSchemaJson = formSchemaJson; IsActive = isActive;
    }
}

public sealed class ServiceRequest : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private ServiceRequest() { }
    public string Number { get; private set; } = default!;
    public Guid RequestTypeId { get; private set; }
    public string RequestTypeCode { get; private set; } = default!;
    public Guid EmployeeId { get; private set; }
    public string PayloadJson { get; private set; } = "{}";
    public List<Guid> AttachmentFileIds { get; private set; } = [];
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }
    public DateTime? ClosedAt { get; private set; }
    public string? Resolution { get; private set; }

    public string SubjectType => WorkflowSubjectTypes.ServiceRequest;

    public static ServiceRequest Create(Guid tenantId, string number, RequestType type, Guid employeeId, string payloadJson, IEnumerable<Guid>? attachments)
    {
        Rule.Ensure(type.IsActive, "inactive_type", "This request type is not available.");
        return new ServiceRequest { TenantId = tenantId, Number = number, RequestTypeId = type.Id, RequestTypeCode = type.Code, EmployeeId = employeeId, PayloadJson = payloadJson, AttachmentFileIds = attachments?.ToList() ?? [], Status = WorkflowStatus.Submitted };
    }

    public void Resolve(string resolution, DateTime at) { Resolution = resolution; ClosedAt = at; }

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?> { ["requestType"] = RequestTypeCode, ["employeeId"] = EmployeeId.ToString() };
    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }
    public void OnWorkflowApproved() { Status = WorkflowStatus.Approved; ClosedAt = DateTime.UtcNow; }
    public void OnWorkflowRejected() { Status = WorkflowStatus.Rejected; ClosedAt = DateTime.UtcNow; }
    public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;
    public void OnWorkflowCancelled() { Status = WorkflowStatus.Cancelled; ClosedAt = DateTime.UtcNow; }
}

/// <summary>Employee request for a letter (salary certificate, NOC, experience letter) generated from a template.</summary>
public sealed class LetterRequest : TenantEntity, IAggregateRoot, IWorkflowSubject
{
    private LetterRequest() { }
    public Guid EmployeeId { get; private set; }
    public Guid TemplateId { get; private set; }
    public string Purpose { get; private set; } = default!;
    public string? Addressee { get; private set; }
    public string Language { get; private set; } = "en";
    public WorkflowStatus Status { get; private set; }
    public Guid? WorkflowInstanceId { get; private set; }
    public Guid? GeneratedFileId { get; private set; }
    public DateTime? GeneratedAt { get; private set; }

    public string SubjectType => WorkflowSubjectTypes.LetterRequest;

    public static LetterRequest Create(Guid tenantId, Guid employeeId, Guid templateId, string purpose, string? addressee, string language) =>
        new() { TenantId = tenantId, EmployeeId = employeeId, TemplateId = templateId, Purpose = Guard.NotEmpty(purpose, nameof(purpose), 500), Addressee = addressee, Language = language, Status = WorkflowStatus.Submitted };

    public void AttachGenerated(Guid fileId, DateTime at)
    {
        Rule.Ensure(Status == WorkflowStatus.Approved, "not_approved", "Letter can only be generated after approval.");
        GeneratedFileId = fileId; GeneratedAt = at;
    }

    public IReadOnlyDictionary<string, object?> GetWorkflowContext() => new Dictionary<string, object?> { ["templateId"] = TemplateId.ToString(), ["purpose"] = Purpose };
    public void OnWorkflowStarted(Guid instanceId) { WorkflowInstanceId = instanceId; Status = WorkflowStatus.InProgress; }
    public void OnWorkflowApproved() { Status = WorkflowStatus.Approved; Raise(new LetterRequestApproved(TenantId, Id)); }
    public void OnWorkflowRejected() => Status = WorkflowStatus.Rejected;
    public void OnWorkflowReturned() => Status = WorkflowStatus.Returned;
    public void OnWorkflowCancelled() => Status = WorkflowStatus.Cancelled;
}

public sealed record LetterRequestApproved(Guid TenantId, Guid LetterRequestId) : DomainEvent;
