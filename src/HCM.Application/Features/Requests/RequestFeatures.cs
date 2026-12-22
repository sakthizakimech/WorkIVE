using System.Globalization;
using System.Net;
using System.Text.Json;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Features.Configuration;
using HCM.Application.Features.Files;
using HCM.Application.Features.Workflow;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Requests;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Domain.Workflow;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Requests;

// ======================= DTOs =======================

public sealed record RequestTypeDto(Guid Id, string Code, LocalizedText Name, string Icon, string Category, string FormSchemaJson, bool IsActive);

public sealed record ServiceRequestDto(Guid Id, string Number, Guid RequestTypeId, string RequestTypeCode, string RequestTypeName, Guid EmployeeId, string EmployeeName,
    string PayloadJson, IReadOnlyList<Guid> AttachmentFileIds, WorkflowStatus Status, Guid? WorkflowInstanceId, string? Resolution, DateTime? ClosedAt, DateTime CreatedAt);

public sealed record LetterTemplateOptionDto(Guid Id, string Code, string Name, string Language, bool RequiresApproval);

public sealed record LetterRequestDto(Guid Id, Guid EmployeeId, string EmployeeName, Guid TemplateId, string TemplateName, string Purpose, string? Addressee, string Language,
    WorkflowStatus Status, Guid? WorkflowInstanceId, Guid? GeneratedFileId, DateTime? GeneratedAt, DateTime CreatedAt);

// ======================= Request types (admin) =======================

[Authenticated, RequireModule(Modules.Ess)]
public sealed record ListRequestTypesQuery(bool IncludeInactive = false) : IQuery<IReadOnlyList<RequestTypeDto>>;

internal sealed class ListRequestTypesHandler(IReadStore db, IAccessService access) : IRequestHandler<ListRequestTypesQuery, IReadOnlyList<RequestTypeDto>>
{
    public async Task<IReadOnlyList<RequestTypeDto>> Handle(ListRequestTypesQuery q, CancellationToken ct)
    {
        var types = db.Query<RequestType>();
        if (q.IncludeInactive) await access.EnsurePermissionAsync(Permissions.Settings.FormManage, ct);
        else types = types.Where(t => t.IsActive);
        var list = await types.OrderBy(t => t.Category).ThenBy(t => t.Code).ToListAsync(ct);
        return list.Select(t => new RequestTypeDto(t.Id, t.Code, t.Name, t.Icon, t.Category, t.FormSchemaJson, t.IsActive)).ToList();
    }
}

[RequirePermission(Permissions.Settings.FormManage), TenantWide]
public sealed record SaveRequestTypeCommand(Guid? Id, string Code, LocalizedText Name, string Category, string Icon, string FormSchemaJson, bool IsActive) : ICommand<Guid>;

public sealed class SaveRequestTypeValidator : AbstractValidator<SaveRequestTypeCommand>
{
    public SaveRequestTypeValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(50).Matches("^[A-Za-z0-9_\\-]+$");
        RuleFor(x => x.Name).Must(n => n.Values.Any(v => !string.IsNullOrWhiteSpace(v))).WithMessage("Name is required.");
        RuleFor(x => x.Category).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Icon).NotEmpty().MaximumLength(60);
        RuleFor(x => x.FormSchemaJson).Must(BeJsonObject).WithMessage("Form schema must be a JSON object.");
    }

    internal static bool BeJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { using var d = JsonDocument.Parse(json); return d.RootElement.ValueKind == JsonValueKind.Object; }
        catch (JsonException) { return false; }
    }
}

internal sealed class SaveRequestTypeHandler(IRepository<RequestType> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveRequestTypeCommand, Guid>
{
    public async Task<Guid> Handle(SaveRequestTypeCommand c, CancellationToken ct)
    {
        RequestType t;
        if (c.Id is null)
        {
            var code = c.Code.Trim().ToUpperInvariant();
            if (await db.Query<RequestType>().AnyAsync(x => x.Code == code, ct)) throw new ConflictException($"Request type {code} already exists.");
            t = RequestType.Create(tenant.RequireTenantId(), code, c.Name, c.Category, c.FormSchemaJson, c.Icon);
            await repo.AddAsync(t, ct);
        }
        else t = await repo.GetRequiredAsync(c.Id.Value, ct);
        t.Update(c.Name, c.Category, c.Icon, c.FormSchemaJson, c.IsActive);
        return t.Id;
    }
}

[RequirePermission(Permissions.Settings.FormManage), TenantWide]
public sealed record DeleteRequestTypeCommand(Guid Id) : ICommand;

internal sealed class DeleteRequestTypeHandler(IRepository<RequestType> repo, IReadStore db) : IRequestHandler<DeleteRequestTypeCommand>
{
    public async Task Handle(DeleteRequestTypeCommand c, CancellationToken ct)
    {
        var t = await repo.GetRequiredAsync(c.Id, ct);
        if (await db.Query<ServiceRequest>().AnyAsync(r => r.RequestTypeId == c.Id, ct))
            throw new ConflictException("This request type has requests; deactivate it instead of deleting.");
        repo.Remove(t);
    }
}

// ======================= Service requests =======================

[RequirePermission(Permissions.Ess.RequestCreate), RequireModule(Modules.Ess)]
public sealed record SubmitServiceRequestCommand(Guid RequestTypeId, string PayloadJson, IReadOnlyList<Guid>? AttachmentFileIds) : ICommand<Guid>;

public sealed class SubmitServiceRequestValidator : AbstractValidator<SubmitServiceRequestCommand>
{
    public SubmitServiceRequestValidator()
    {
        RuleFor(x => x.PayloadJson).Must(SaveRequestTypeValidator.BeJsonObject).WithMessage("Request data must be a JSON object.")
            .Must(p => p.Length <= 64_000).WithMessage("Request data is too large.");
        RuleFor(x => x.AttachmentFileIds).Must(a => a is null || a.Count <= 10).WithMessage("At most 10 attachments.");
    }
}

internal sealed class SubmitServiceRequestHandler(IRepository<ServiceRequest> repo, IReadStore db, ICurrentUser user, ITenantContext tenant, IWorkflowEngine workflow,
    INumberSequenceService sequences) : IRequestHandler<SubmitServiceRequestCommand, Guid>
{
    public async Task<Guid> Handle(SubmitServiceRequestCommand c, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var me2 = user.RequireUserId();
        var type = await db.Query<RequestType>().FirstOrDefaultAsync(t => t.Id == c.RequestTypeId, ct) ?? throw new NotFoundException("RequestType", c.RequestTypeId);
        RequiredFields.Validate(type.FormSchemaJson, c.PayloadJson);
        var attachments = c.AttachmentFileIds?.Distinct().ToList() ?? [];
        if (attachments.Count > 0)
        {
            var owned = await db.Query<Domain.Files.StoredFile>().CountAsync(f => attachments.Contains(f.Id) && f.UploadedByUserId == me2, ct);
            if (owned != attachments.Count) throw new ForbiddenException("Attachments must be files you uploaded.");
        }
        var emp = await db.Query<Employee>().Where(e => e.Id == me).Select(e => new { e.DisplayName, e.LegalEntityId }).FirstAsync(ct);
        var leCode = await db.Query<LegalEntity>().Where(l => l.Id == emp.LegalEntityId).Select(l => l.Code).FirstOrDefaultAsync(ct);
        var number = await sequences.NextAsync("REQUEST", ct, leCode);
        var req = ServiceRequest.Create(tenant.RequireTenantId(), number, type, me, c.PayloadJson, attachments);
        await repo.AddAsync(req, ct);
        await workflow.SubmitAsync(req, $"{type.Name.Resolve(user.Culture)} – {emp.DisplayName} ({number})", null, me, ct);
        return req.Id;
    }
}

/// <summary>Enforces "required" flags of the form-builder schema ({"fields":[{"key","required"}]}).</summary>
internal static class RequiredFields
{
    public static void Validate(string schemaJson, string payloadJson)
    {
        using var schema = JsonDocument.Parse(string.IsNullOrWhiteSpace(schemaJson) ? "{}" : schemaJson);
        using var payload = JsonDocument.Parse(payloadJson);
        if (!schema.RootElement.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Array) return;
        var missing = new List<string>();
        foreach (var f in fields.EnumerateArray())
        {
            if (!f.TryGetProperty("key", out var k) || k.ValueKind != JsonValueKind.String) continue;
            var required = f.TryGetProperty("required", out var r) && r.ValueKind == JsonValueKind.True;
            if (!required) continue;
            var key = k.GetString()!;
            if (!payload.RootElement.TryGetProperty(key, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || (v.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(v.GetString())))
                missing.Add(f.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString()! : key);
        }
        if (missing.Count > 0) throw new DomainException($"Required fields are missing: {string.Join(", ", missing)}.", "required_fields");
    }
}

[Authenticated, RequireModule(Modules.Ess)]
public sealed record ListServiceRequestsQuery(bool Mine, Guid? RequestTypeId, WorkflowStatus? Status, string? Search, int Page = 1, int PageSize = 25)
    : IQuery<PagedResult<ServiceRequestDto>>;

internal sealed class ListServiceRequestsHandler(IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<ListServiceRequestsQuery, PagedResult<ServiceRequestDto>>
{
    public async Task<PagedResult<ServiceRequestDto>> Handle(ListServiceRequestsQuery q, CancellationToken ct)
    {
        var requests = db.Query<ServiceRequest>();
        if (q.Mine) { var me = user.RequireEmployeeId(); requests = requests.Where(r => r.EmployeeId == me); }
        else
        {
            await access.EnsurePermissionAsync(Permissions.Workflow.ViewAll, ct);
            var filter = await access.EmployeeFilterAsync(Permissions.Workflow.ViewAll, ct);
            var ids = db.Query<Employee>().Where(filter).Select(e => e.Id);
            requests = requests.Where(r => ids.Contains(r.EmployeeId));
        }
        if (q.RequestTypeId is { } typeId) requests = requests.Where(r => r.RequestTypeId == typeId);
        if (q.Status is { } s) requests = requests.Where(r => r.Status == s);
        var joined = from r in requests
                     join e in db.Query<Employee>() on r.EmployeeId equals e.Id
                     join t in db.Query<RequestType>() on r.RequestTypeId equals t.Id
                     select new { r, e.DisplayName, e.EmployeeNumber, t.Name };
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim();
            joined = joined.Where(x => x.r.Number.Contains(term) || x.DisplayName.Contains(term) || x.EmployeeNumber.Contains(term));
        }
        var total = await joined.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var page = await joined.OrderByDescending(x => x.r.CreatedAt).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<ServiceRequestDto>(page.Select(x => Map(x.r, x.DisplayName, x.Name.Resolve(user.Culture))).ToList(), total, Math.Max(q.Page, 1), size);
    }

    internal static ServiceRequestDto Map(ServiceRequest r, string employeeName, string typeName) =>
        new(r.Id, r.Number, r.RequestTypeId, r.RequestTypeCode, typeName, r.EmployeeId, employeeName, r.PayloadJson, r.AttachmentFileIds, r.Status, r.WorkflowInstanceId,
            r.Resolution, r.ClosedAt, r.CreatedAt);
}

[Authenticated, RequireModule(Modules.Ess)]
public sealed record GetServiceRequestQuery(Guid Id) : IQuery<ServiceRequestDto>;

internal sealed class GetServiceRequestHandler(IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<GetServiceRequestQuery, ServiceRequestDto>
{
    public async Task<ServiceRequestDto> Handle(GetServiceRequestQuery q, CancellationToken ct)
    {
        var r = await db.Query<ServiceRequest>().FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("ServiceRequest", q.Id);
        if (r.EmployeeId != user.EmployeeId && !await IsApproverAsync(r, ct) && !await access.CanAccessEmployeeAsync(r.EmployeeId, Permissions.Workflow.ViewAll, ct))
            throw new ForbiddenException("You cannot view this request.");
        var emp = await db.Query<Employee>().Where(e => e.Id == r.EmployeeId).Select(e => e.DisplayName).FirstAsync(ct);
        var type = await db.Query<RequestType>().Where(t => t.Id == r.RequestTypeId).Select(t => t.Name).FirstAsync(ct);
        return ListServiceRequestsHandler.Map(r, emp, type.Resolve(user.Culture));
    }

    private async Task<bool> IsApproverAsync(ServiceRequest r, CancellationToken ct) =>
        r.WorkflowInstanceId is { } wi && user.UserId is { } uid && await db.Query<WorkflowTask>().AnyAsync(t => t.WorkflowInstanceId == wi && t.AssigneeUserId == uid, ct);
}

/// <summary>Fulfilment note recorded by HR after an approved request has been actioned.</summary>
[RequirePermission(Permissions.Workflow.Admin)]
public sealed record ResolveServiceRequestCommand(Guid Id, string Resolution) : ICommand;

public sealed class ResolveServiceRequestValidator : AbstractValidator<ResolveServiceRequestCommand>
{
    public ResolveServiceRequestValidator() => RuleFor(x => x.Resolution).NotEmpty().MaximumLength(2000);
}

internal sealed class ResolveServiceRequestHandler(IRepository<ServiceRequest> repo, IClock clock, IUserDirectory users, INotificationService notifications)
    : IRequestHandler<ResolveServiceRequestCommand>
{
    public async Task Handle(ResolveServiceRequestCommand c, CancellationToken ct)
    {
        var r = await repo.GetRequiredAsync(c.Id, ct);
        if (r.Status != WorkflowStatus.Approved) throw new DomainException("Only approved requests can be resolved.", "not_approved");
        r.Resolve(c.Resolution.Trim(), clock.UtcNow);
        if (await users.FindByEmployeeAsync(r.EmployeeId, ct) is { } u)
            await notifications.NotifyAsync(new NotificationRequest(r.TenantId, [u.UserId], "request.resolved",
                new Dictionary<string, string> { ["number"] = r.Number, ["resolution"] = r.Resolution ?? "" }, $"/requests/service/{r.Id}"), ct);
    }
}

// ======================= Letters =======================

[Authenticated, RequireModule(Modules.Ess)]
public sealed record ListLetterTemplatesQuery : IQuery<IReadOnlyList<LetterTemplateOptionDto>>;

internal sealed class ListLetterTemplatesHandler(IReadStore db, ICurrentUser user) : IRequestHandler<ListLetterTemplatesQuery, IReadOnlyList<LetterTemplateOptionDto>>
{
    public async Task<IReadOnlyList<LetterTemplateOptionDto>> Handle(ListLetterTemplatesQuery q, CancellationToken ct)
    {
        var list = await db.Query<DocumentTemplate>().Where(t => t.IsActive && t.AvailableInEss && t.Category == "letter").OrderBy(t => t.Code).ToListAsync(ct);
        return list.Select(t => new LetterTemplateOptionDto(t.Id, t.Code, t.Name.Resolve(user.Culture), t.Language, t.RequiresApproval)).ToList();
    }
}

[RequirePermission(Permissions.Ess.RequestCreate), RequireModule(Modules.Ess)]
public sealed record RequestLetterCommand(Guid TemplateId, string Purpose, string? Addressee) : ICommand<Guid>;

public sealed class RequestLetterValidator : AbstractValidator<RequestLetterCommand>
{
    public RequestLetterValidator()
    {
        RuleFor(x => x.Purpose).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Addressee).MaximumLength(300);
    }
}

internal sealed class RequestLetterHandler(IRepository<LetterRequest> repo, IReadStore db, ICurrentUser user, ITenantContext tenant, IWorkflowEngine workflow)
    : IRequestHandler<RequestLetterCommand, Guid>
{
    public async Task<Guid> Handle(RequestLetterCommand c, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var tpl = await db.Query<DocumentTemplate>().FirstOrDefaultAsync(t => t.Id == c.TemplateId && t.IsActive && t.AvailableInEss, ct)
            ?? throw new NotFoundException("DocumentTemplate", c.TemplateId);
        if (await db.Query<LetterRequest>().AnyAsync(l => l.EmployeeId == me && l.TemplateId == c.TemplateId
                && (l.Status == WorkflowStatus.Submitted || l.Status == WorkflowStatus.InProgress), ct))
            throw new ConflictException("You already have a pending request for this letter.");
        var req = LetterRequest.Create(tenant.RequireTenantId(), me, tpl.Id, c.Purpose.Trim(), c.Addressee?.Trim(), tpl.Language);
        await repo.AddAsync(req, ct);
        if (tpl.RequiresApproval)
        {
            var name = await db.Query<Employee>().Where(e => e.Id == me).Select(e => e.DisplayName).FirstAsync(ct);
            await workflow.SubmitAsync(req, $"{tpl.Name.Resolve(user.Culture)} – {name}", c.Purpose, me, ct);
        }
        else req.OnWorkflowApproved(); // raises LetterRequestApproved → generated in the same transaction
        return req.Id;
    }
}

[Authenticated, RequireModule(Modules.Ess)]
public sealed record ListLetterRequestsQuery(bool Mine, WorkflowStatus? Status, int Page = 1, int PageSize = 25) : IQuery<PagedResult<LetterRequestDto>>;

internal sealed class ListLetterRequestsHandler(IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<ListLetterRequestsQuery, PagedResult<LetterRequestDto>>
{
    public async Task<PagedResult<LetterRequestDto>> Handle(ListLetterRequestsQuery q, CancellationToken ct)
    {
        var letters = db.Query<LetterRequest>();
        if (q.Mine) { var me = user.RequireEmployeeId(); letters = letters.Where(l => l.EmployeeId == me); }
        else
        {
            await access.EnsurePermissionAsync(Permissions.Workflow.ViewAll, ct);
            var filter = await access.EmployeeFilterAsync(Permissions.Workflow.ViewAll, ct);
            var ids = db.Query<Employee>().Where(filter).Select(e => e.Id);
            letters = letters.Where(l => ids.Contains(l.EmployeeId));
        }
        if (q.Status is { } s) letters = letters.Where(l => l.Status == s);
        var joined = from l in letters
                     join e in db.Query<Employee>() on l.EmployeeId equals e.Id
                     join t in db.Query<DocumentTemplate>() on l.TemplateId equals t.Id
                     select new { l, e.DisplayName, t.Name };
        var total = await joined.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var page = await joined.OrderByDescending(x => x.l.CreatedAt).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<LetterRequestDto>(page.Select(x => new LetterRequestDto(x.l.Id, x.l.EmployeeId, x.DisplayName, x.l.TemplateId, x.Name.Resolve(user.Culture),
            x.l.Purpose, x.l.Addressee, x.l.Language, x.l.Status, x.l.WorkflowInstanceId, x.l.GeneratedFileId, x.l.GeneratedAt, x.l.CreatedAt)).ToList(), total, Math.Max(q.Page, 1), size);
    }
}

/// <summary>Re-renders an approved letter (e.g. after the template was corrected).</summary>
[RequirePermission(Permissions.Settings.TemplateManage)]
public sealed record RegenerateLetterCommand(Guid Id) : ICommand<Guid>;

internal sealed class RegenerateLetterHandler(IRepository<LetterRequest> repo, LetterGenerator generator, IClock clock) : IRequestHandler<RegenerateLetterCommand, Guid>
{
    public async Task<Guid> Handle(RegenerateLetterCommand c, CancellationToken ct)
    {
        var l = await repo.GetRequiredAsync(c.Id, ct);
        var fileId = await generator.GenerateAsync(l, ct);
        l.AttachGenerated(fileId, clock.UtcNow);
        return fileId;
    }
}

/// <summary>Renders a letter template with employee/company merge fields into a branded PDF.</summary>
public sealed class LetterGenerator(IReadStore db, ITemplateRenderer renderer, IPdfGenerator pdf, IFileService files, IClock clock)
{
    public async Task<Guid> GenerateAsync(LetterRequest l, CancellationToken ct)
    {
        var tpl = await db.Query<DocumentTemplate>().FirstOrDefaultAsync(t => t.Id == l.TemplateId, ct) ?? throw new NotFoundException("DocumentTemplate", l.TemplateId);
        var tenant = await db.Query<Tenant>().FirstAsync(t => t.Id == l.TenantId, ct);
        var data = await MergeDataAsync(l, tpl, ct);
        var body = renderer.Render(tpl.BodyHtml, data);
        var rtl = l.Language.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
        var bytes = pdf.RenderDocument(new PdfDocumentModel(tpl.Name.Resolve(l.Language), data["letter.reference"], body, tenant.Branding.LogoUrl, tenant.Branding.PrimaryColor,
            data["company.name"] + (string.IsNullOrEmpty(data["company.address"]) ? "" : " · " + data["company.address"]), rtl));
        var fileName = $"{tpl.Code}-{data["employee.number"]}-{clock.UtcNow:yyyyMMdd}.pdf";
        var stored = await files.SaveAsync(fileName, "application/pdf", bytes, "letter", "Letter", l.Id, false, ct);
        return stored.Id;
    }

    /// <summary>Merge values (HTML-encoded: the renderer substitutes verbatim).</summary>
    internal async Task<Dictionary<string, string>> MergeDataAsync(LetterRequest l, DocumentTemplate tpl, CancellationToken ct)
    {
        var e = await db.Query<Employee>().FirstAsync(x => x.Id == l.EmployeeId, ct);
        var le = await db.Query<LegalEntity>().FirstAsync(x => x.Id == e.LegalEntityId, ct);
        var dept = await db.Query<Department>().Where(d => d.Id == e.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync(ct);
        var ci = CultureInfo.GetCultureInfo(l.Language.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? "ar-AE" : "en-GB");
        var today = clock.UtcNow;
        var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["employee.name"] = e.DisplayName,
            ["employee.fullName"] = e.Name.FullName,
            ["employee.number"] = e.EmployeeNumber,
            ["employee.jobTitle"] = e.JobTitle,
            ["employee.department"] = dept ?? "",
            ["employee.hireDate"] = e.HireDate.ToString("d MMMM yyyy", ci),
            ["employee.lastWorkingDate"] = e.LastWorkingDate?.ToString("d MMMM yyyy", ci) ?? "",
            ["employee.nationality"] = e.Nationality ?? "",
            ["employee.nationalId"] = e.NationalIdNumber ?? "",
            ["employee.gender"] = e.Gender.ToString(),
            ["employee.title"] = e.Gender == Gender.Female ? "Ms." : e.Gender == Gender.Male ? "Mr." : "",
            ["employee.serviceYears"] = Math.Round((today.Date - e.HireDate.ToDateTime(TimeOnly.MinValue)).TotalDays / 365.25, 1).ToString(CultureInfo.InvariantCulture),
            ["company.name"] = le.Name,
            ["company.address"] = le.Address is { } a ? string.Join(", ", new[] { a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.CountryCode }.Where(s => !string.IsNullOrWhiteSpace(s))) : "",
            ["company.registrationNumber"] = le.RegistrationNumber ?? "",
            ["letter.date"] = today.ToString("d MMMM yyyy", ci),
            ["letter.purpose"] = l.Purpose,
            ["letter.addressee"] = string.IsNullOrWhiteSpace(l.Addressee) ? "To Whom It May Concern" : l.Addressee,
            ["letter.reference"] = $"{tpl.Code}/{e.EmployeeNumber}/{today:yyyyMMdd}",
        };
        // Salary figures are only loaded when the template actually uses them.
        if (tpl.MergeFields.Any(f => f.StartsWith("salary.", StringComparison.OrdinalIgnoreCase)))
        {
            var asOf = DateOnly.FromDateTime(today);
            var salary = await db.Query<SalaryRecord>().Include(s => s.Components)
                .Where(s => s.EmployeeId == e.Id && s.EffectiveFrom <= asOf && (s.EffectiveTo == null || s.EffectiveTo >= asOf)).FirstOrDefaultAsync(ct);
            if (salary is not null)
            {
                var gross = salary.MonthlyGross;
                data["salary.currency"] = salary.Currency;
                data["salary.monthlyGross"] = gross.ToString("N2", ci);
                data["salary.annualGross"] = (gross * 12).ToString("N2", ci);
                foreach (var comp in salary.Components) data[$"salary.{comp.ComponentCode.ToLowerInvariant()}"] = comp.Amount.ToString("N2", ci);
            }
        }
        foreach (var k in data.Keys.ToList()) data[k] = WebUtility.HtmlEncode(data[k]);
        foreach (var f in tpl.MergeFields) data.TryAdd(f, "");
        return data;
    }
}

internal sealed class LetterEventHandlers(IRepository<LetterRequest> repo, LetterGenerator generator, IClock clock, IUserDirectory users, INotificationService notifications)
    : INotificationHandler<DomainEventNotification<LetterRequestApproved>>
{
    public async Task Handle(DomainEventNotification<LetterRequestApproved> n, CancellationToken ct)
    {
        var l = await repo.GetRequiredAsync(n.Event.LetterRequestId, ct);
        var fileId = await generator.GenerateAsync(l, ct);
        l.AttachGenerated(fileId, clock.UtcNow);
        if (await users.FindByEmployeeAsync(l.EmployeeId, ct) is { } u)
            await notifications.NotifyAsync(new NotificationRequest(l.TenantId, [u.UserId], "letter.ready", new Dictionary<string, string> { ["purpose"] = l.Purpose },
                $"/requests/letters/{l.Id}"), ct);
    }
}
