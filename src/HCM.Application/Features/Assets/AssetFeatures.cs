using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Workflow;
using HCM.Domain.Assets;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Assets;

// ======================= DTOs =======================

public sealed record AssetCategoryDto(Guid Id, string Code, LocalizedText Name, string Icon, DepreciationMethod DepreciationMethod, int UsefulLifeMonths, decimal SalvagePercent,
    bool RequiresHandoverSignature, bool BlocksFinalSettlement, string AttributeSchemaJson, bool IsActive, int AssetCount);

public sealed record AssetListItemDto(Guid Id, string Tag, string Name, Guid CategoryId, string CategoryName, string? SerialNumber, AssetStatus Status, AssetCondition Condition,
    Guid? CurrentEmployeeId, string? CurrentEmployeeName, Guid? BranchId, DateOnly? WarrantyExpiry, decimal? PurchaseCost, string? Currency);

public sealed record AssetAssignmentDto(Guid Id, Guid EmployeeId, string EmployeeName, DateOnly AssignedOn, DateOnly? ExpectedReturnOn, DateOnly? ReturnedOn,
    AssetCondition ConditionOut, AssetCondition? ConditionIn, Guid? HandoverSignatureFileId, Guid? ReturnSignatureFileId, string? Notes);

public sealed record MaintenanceRecordDto(Guid Id, DateOnly StartedOn, DateOnly? CompletedOn, string Description, string? Vendor, decimal? Cost, string? Resolution);

public sealed record AssetDetailDto(Guid Id, string Tag, string Name, Guid CategoryId, string CategoryName, string? SerialNumber, string? Manufacturer, string? Model, string? Vendor,
    string? InvoiceNumber, DateOnly? PurchaseDate, decimal? PurchaseCost, string? Currency, decimal BookValue, DateOnly? WarrantyExpiry, DateOnly? NextMaintenanceDue,
    AssetStatus Status, AssetCondition Condition, Guid? LegalEntityId, Guid? BranchId, Guid? CurrentEmployeeId, string? CurrentEmployeeName, string AttributesJson,
    Guid? PhotoFileId, DateOnly? DisposedOn, DisposalMethod? DisposalMethod, decimal? DisposalValue, string QrPayload,
    IReadOnlyList<AssetAssignmentDto> Assignments, IReadOnlyList<MaintenanceRecordDto> Maintenance);

public sealed record AssetRequestDto(Guid Id, Guid EmployeeId, string EmployeeName, Guid CategoryId, string CategoryName, string Justification, DateOnly? NeededBy,
    WorkflowStatus Status, Guid? WorkflowInstanceId, Guid? FulfilledAssetId, DateTime? FulfilledAt, DateTime CreatedAt);

internal sealed class AssetWithHistorySpec : Specification<Asset>
{
    public AssetWithHistorySpec(Guid id)
    {
        Where(a => a.Id == id);
        Include(nameof(Asset.Assignments));
        Include(nameof(Asset.Maintenance));
    }
}

// ======================= Categories =======================

[RequirePermission(Permissions.Assets.View, Permissions.Assets.CategoryManage, Permissions.Assets.RequestCreate), RequireModule(Modules.Assets)]
public sealed record ListAssetCategoriesQuery(bool IncludeInactive = false) : IQuery<IReadOnlyList<AssetCategoryDto>>;

internal sealed class ListAssetCategoriesHandler(IReadStore db) : IRequestHandler<ListAssetCategoriesQuery, IReadOnlyList<AssetCategoryDto>>
{
    public async Task<IReadOnlyList<AssetCategoryDto>> Handle(ListAssetCategoriesQuery q, CancellationToken ct)
    {
        var cats = db.Query<AssetCategory>();
        if (!q.IncludeInactive) cats = cats.Where(c => c.IsActive);
        var counts = await db.Query<Asset>().Where(a => a.Status != AssetStatus.Disposed).GroupBy(a => a.CategoryId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return (await cats.OrderBy(c => c.Code).ToListAsync(ct)).Select(c => new AssetCategoryDto(c.Id, c.Code, c.Name, c.Icon, c.DepreciationMethod, c.UsefulLifeMonths, c.SalvagePercent,
            c.RequiresHandoverSignature, c.BlocksFinalSettlement, c.AttributeSchemaJson, c.IsActive, counts.GetValueOrDefault(c.Id))).ToList();
    }
}

[RequirePermission(Permissions.Assets.CategoryManage), RequireModule(Modules.Assets)]
public sealed record SaveAssetCategoryCommand(Guid? Id, string Code, LocalizedText Name, string Icon, DepreciationMethod DepreciationMethod, int UsefulLifeMonths, decimal SalvagePercent,
    bool RequiresHandoverSignature, bool BlocksFinalSettlement, string? AttributeSchemaJson, bool IsActive) : ICommand<Guid>;

public sealed class SaveAssetCategoryValidator : AbstractValidator<SaveAssetCategoryCommand>
{
    public SaveAssetCategoryValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Name).Must(n => n.Values.Any(v => !string.IsNullOrWhiteSpace(v))).WithMessage("Name is required.");
        RuleFor(x => x.UsefulLifeMonths).InclusiveBetween(0, 600);
        RuleFor(x => x.SalvagePercent).InclusiveBetween(0, 100);
    }
}

internal sealed class SaveAssetCategoryHandler(IRepository<AssetCategory> repo, IReadStore db, ITenantContext tenant) : IRequestHandler<SaveAssetCategoryCommand, Guid>
{
    public async Task<Guid> Handle(SaveAssetCategoryCommand c, CancellationToken ct)
    {
        AssetCategory cat;
        if (c.Id is null)
        {
            if (await db.Query<AssetCategory>().AnyAsync(x => x.Code == c.Code.ToUpper(), ct)) throw new ConflictException($"Category {c.Code} already exists.");
            cat = AssetCategory.Create(tenant.RequireTenantId(), c.Code, c.Name, c.DepreciationMethod, c.UsefulLifeMonths, c.SalvagePercent, c.Icon);
            await repo.AddAsync(cat, ct);
        }
        else cat = await repo.GetRequiredAsync(c.Id.Value, ct);
        cat.Update(c.Name, c.Icon, c.DepreciationMethod, c.UsefulLifeMonths, c.SalvagePercent, c.RequiresHandoverSignature, c.BlocksFinalSettlement, c.AttributeSchemaJson ?? "[]", c.IsActive);
        return cat.Id;
    }
}

// ======================= Register =======================

[RequirePermission(Permissions.Assets.View), RequireModule(Modules.Assets)]
public sealed record ListAssetsQuery(string? Search, Guid? CategoryId, AssetStatus? Status, Guid? BranchId, Guid? EmployeeId, bool WarrantyExpiringOnly = false,
    int Page = 1, int PageSize = 25) : IQuery<PagedResult<AssetListItemDto>>;

internal sealed class ListAssetsHandler(IReadStore db, IClock clock, ISettingsProvider<AssetSettings> settings) : IRequestHandler<ListAssetsQuery, PagedResult<AssetListItemDto>>
{
    public async Task<PagedResult<AssetListItemDto>> Handle(ListAssetsQuery q, CancellationToken ct)
    {
        var assets = db.Query<Asset>();
        if (!string.IsNullOrWhiteSpace(q.Search))
            assets = assets.Where(a => a.Tag.Contains(q.Search) || a.Name.Contains(q.Search) || (a.SerialNumber != null && a.SerialNumber.Contains(q.Search)));
        if (q.CategoryId is not null) assets = assets.Where(a => a.CategoryId == q.CategoryId);
        if (q.Status is not null) assets = assets.Where(a => a.Status == q.Status);
        if (q.BranchId is not null) assets = assets.Where(a => a.BranchId == q.BranchId);
        if (q.EmployeeId is not null) assets = assets.Where(a => a.CurrentEmployeeId == q.EmployeeId);
        if (q.WarrantyExpiringOnly)
        {
            var cfg = await settings.GetAsync(null, ct);
            var today = clock.TodayIn("UTC");
            var limit = today.AddDays(cfg.WarrantyAlertDays);
            assets = assets.Where(a => a.WarrantyExpiry != null && a.WarrantyExpiry >= today && a.WarrantyExpiry <= limit);
        }
        var total = await assets.CountAsync(ct);
        var page = new PageRequest(q.Page, q.PageSize);
        var rows = await (from a in assets
                          join c in db.Query<AssetCategory>() on a.CategoryId equals c.Id
                          join e in db.Query<Employee>() on a.CurrentEmployeeId equals e.Id into emp
                          from e in emp.DefaultIfEmpty()
                          orderby a.Tag
                          select new { a, c.Name, EmployeeName = e != null ? e.DisplayName : null })
            .Skip(page.Skip).Take(page.SafePageSize).ToListAsync(ct);
        var items = rows.Select(r => new AssetListItemDto(r.a.Id, r.a.Tag, r.a.Name, r.a.CategoryId, r.Name.Resolve("en"), r.a.SerialNumber, r.a.Status, r.a.Condition,
            r.a.CurrentEmployeeId, r.EmployeeName, r.a.BranchId, r.a.WarrantyExpiry, r.a.PurchaseCost, r.a.Currency)).ToList();
        return new PagedResult<AssetListItemDto>(items, total, page.SafePage, page.SafePageSize);
    }
}

[Authenticated, RequireModule(Modules.Assets)]
public sealed record GetAssetQuery(Guid Id) : IQuery<AssetDetailDto>;

internal sealed class GetAssetHandler(IReadStore db, IAccessService access, ICurrentUser user, IClock clock) : IRequestHandler<GetAssetQuery, AssetDetailDto>
{
    public async Task<AssetDetailDto> Handle(GetAssetQuery q, CancellationToken ct)
    {
        var a = await db.Query<Asset>().Include(x => x.Assignments).Include(x => x.Maintenance).FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("Asset", q.Id);
        if (a.CurrentEmployeeId != user.EmployeeId || user.EmployeeId is null) await access.EnsurePermissionAsync(Permissions.Assets.View, ct);
        var cat = await db.Query<AssetCategory>().FirstAsync(c => c.Id == a.CategoryId, ct);
        var empIds = a.Assignments.Select(x => x.EmployeeId).Distinct().ToList();
        var names = await db.Query<Employee>().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);
        return new AssetDetailDto(a.Id, a.Tag, a.Name, a.CategoryId, cat.Name.Resolve(user.Culture), a.SerialNumber, a.Manufacturer, a.Model, a.Vendor, a.InvoiceNumber, a.PurchaseDate,
            a.PurchaseCost, a.Currency, a.BookValue(clock.TodayIn("UTC"), cat), a.WarrantyExpiry, a.NextMaintenanceDue, a.Status, a.Condition, a.LegalEntityId, a.BranchId,
            a.CurrentEmployeeId, a.CurrentEmployeeId is { } cur ? names.GetValueOrDefault(cur) : null, a.AttributesJson, a.PhotoFileId, a.DisposedOn, a.DisposalMethod, a.DisposalValue,
            a.QrPayload,
            a.Assignments.Select(x => new AssetAssignmentDto(x.Id, x.EmployeeId, names.GetValueOrDefault(x.EmployeeId, ""), x.AssignedOn, x.ExpectedReturnOn, x.ReturnedOn,
                x.ConditionOut, x.ConditionIn, x.HandoverSignatureFileId, x.ReturnSignatureFileId, x.Notes)).ToList(),
            a.Maintenance.Select(m => new MaintenanceRecordDto(m.Id, m.StartedOn, m.CompletedOn, m.Description, m.Vendor, m.Cost, m.Resolution)).ToList());
    }
}

/// <summary>Resolves a scanned QR/barcode payload ("HCM-ASSET:{tenant}:{tag}") or a plain tag.</summary>
[RequirePermission(Permissions.Assets.View), RequireModule(Modules.Assets)]
public sealed record LookupAssetByCodeQuery(string Code) : IQuery<Guid>;

internal sealed class LookupAssetByCodeHandler(IReadStore db) : IRequestHandler<LookupAssetByCodeQuery, Guid>
{
    public async Task<Guid> Handle(LookupAssetByCodeQuery q, CancellationToken ct)
    {
        var tag = q.Code.StartsWith("HCM-ASSET:", StringComparison.Ordinal) ? q.Code.Split(':').Last() : q.Code;
        tag = tag.Trim().ToUpperInvariant();
        return await db.Query<Asset>().Where(a => a.Tag == tag).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Asset", tag);
    }
}

[Authenticated, RequireModule(Modules.Assets)]
public sealed record GetMyAssetsQuery : IQuery<IReadOnlyList<AssetListItemDto>>;

internal sealed class GetMyAssetsHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyAssetsQuery, IReadOnlyList<AssetListItemDto>>
{
    public async Task<IReadOnlyList<AssetListItemDto>> Handle(GetMyAssetsQuery q, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var rows = await (from a in db.Query<Asset>()
                          join c in db.Query<AssetCategory>() on a.CategoryId equals c.Id
                          where a.CurrentEmployeeId == me
                          orderby a.Tag
                          select new { a, c.Name }).ToListAsync(ct);
        return rows.Select(r => new AssetListItemDto(r.a.Id, r.a.Tag, r.a.Name, r.a.CategoryId, r.Name.Resolve(user.Culture), r.a.SerialNumber, r.a.Status, r.a.Condition,
            r.a.CurrentEmployeeId, null, r.a.BranchId, r.a.WarrantyExpiry, null, null)).ToList();
    }
}

[RequirePermission(Permissions.Assets.Manage), RequireModule(Modules.Assets)]
public sealed record RegisterAssetCommand(string? Tag, string Name, Guid CategoryId, string? SerialNumber, string? Manufacturer, string? Model, string? Vendor, string? InvoiceNumber,
    DateOnly? PurchaseDate, decimal? PurchaseCost, string? Currency, DateOnly? WarrantyExpiry, DateOnly? NextMaintenanceDue, Guid? LegalEntityId, Guid? BranchId,
    AssetCondition Condition, string? AttributesJson) : ICommand<Guid>;

public sealed class RegisterAssetValidator : AbstractValidator<RegisterAssetCommand>
{
    public RegisterAssetValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Tag).MaximumLength(50);
        RuleFor(x => x.PurchaseCost).GreaterThanOrEqualTo(0).When(x => x.PurchaseCost is not null);
        RuleFor(x => x.Currency).Length(3).When(x => x.Currency is not null);
    }
}

internal sealed class RegisterAssetHandler(IRepository<Asset> repo, IReadStore db, ITenantContext tenant, INumberSequenceService sequences) : IRequestHandler<RegisterAssetCommand, Guid>
{
    public async Task<Guid> Handle(RegisterAssetCommand c, CancellationToken ct)
    {
        if (!await db.Query<AssetCategory>().AnyAsync(x => x.Id == c.CategoryId && x.IsActive, ct)) throw new NotFoundException("AssetCategory", c.CategoryId);
        var tag = string.IsNullOrWhiteSpace(c.Tag) ? await sequences.NextAsync("ASSET", ct) : c.Tag.Trim().ToUpperInvariant();
        if (await db.Query<Asset>().AnyAsync(a => a.Tag == tag, ct)) throw new ConflictException($"Asset tag {tag} is already used.");
        if (!string.IsNullOrWhiteSpace(c.SerialNumber) && await db.Query<Asset>().AnyAsync(a => a.SerialNumber == c.SerialNumber && a.CategoryId == c.CategoryId, ct))
            throw new ConflictException($"An asset with serial number {c.SerialNumber} already exists in this category.");
        var asset = Asset.Register(tenant.RequireTenantId(), tag, c.Name, c.CategoryId, c.SerialNumber, c.Manufacturer, c.Model, c.Vendor, c.PurchaseDate, c.PurchaseCost,
            c.Currency, c.WarrantyExpiry, c.LegalEntityId, c.BranchId, c.Condition, c.AttributesJson);
        asset.UpdateDetails(c.Name, c.SerialNumber, c.Manufacturer, c.Model, c.Vendor, c.InvoiceNumber, c.WarrantyExpiry, c.NextMaintenanceDue, c.BranchId, c.AttributesJson ?? "{}");
        await repo.AddAsync(asset, ct);
        return asset.Id;
    }
}

[RequirePermission(Permissions.Assets.Manage), RequireModule(Modules.Assets)]
public sealed record UpdateAssetCommand(Guid Id, string Name, string? SerialNumber, string? Manufacturer, string? Model, string? Vendor, string? InvoiceNumber,
    DateOnly? WarrantyExpiry, DateOnly? NextMaintenanceDue, Guid? BranchId, string? AttributesJson, Guid? PhotoFileId) : ICommand;

internal sealed class UpdateAssetHandler(IRepository<Asset> repo) : IRequestHandler<UpdateAssetCommand>
{
    public async Task Handle(UpdateAssetCommand c, CancellationToken ct)
    {
        var a = await repo.GetRequiredAsync(c.Id, ct);
        a.UpdateDetails(c.Name, c.SerialNumber, c.Manufacturer, c.Model, c.Vendor, c.InvoiceNumber, c.WarrantyExpiry, c.NextMaintenanceDue, c.BranchId, c.AttributesJson ?? "{}");
        a.SetPhoto(c.PhotoFileId);
    }
}

[RequirePermission(Permissions.Assets.Assign), RequireModule(Modules.Assets)]
public sealed record AssignAssetCommand(Guid AssetId, Guid EmployeeId, DateOnly AssignedOn, DateOnly? ExpectedReturnOn, Guid? SignatureFileId, string? Notes, Guid? FulfilsRequestId)
    : ICommand<Guid>;

internal sealed class AssignAssetHandler(IRepository<Asset> assets, IRepository<AssetRequest> requests, IReadStore db, IAccessService access, ISettingsProvider<AssetSettings> settings, IClock clock)
    : IRequestHandler<AssignAssetCommand, Guid>
{
    public async Task<Guid> Handle(AssignAssetCommand c, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(c.EmployeeId, Permissions.Assets.Assign, ct);
        var employee = await db.Query<Employee>().FirstOrDefaultAsync(e => e.Id == c.EmployeeId, ct) ?? throw new NotFoundException("Employee", c.EmployeeId);
        if (employee.Status == EmploymentStatus.Terminated) throw new DomainException("Assets cannot be assigned to separated employees.", "employee_inactive");
        var asset = await assets.FirstOrDefaultAsync(new AssetWithHistorySpec(c.AssetId), ct) ?? throw new NotFoundException("Asset", c.AssetId);
        var cat = await db.Query<AssetCategory>().FirstAsync(x => x.Id == asset.CategoryId, ct);
        var cfg = await settings.GetAsync(new SettingContext(employee.CountryCode, employee.LegalEntityId), ct);
        var assignment = asset.Assign(c.EmployeeId, c.AssignedOn, c.ExpectedReturnOn, c.SignatureFileId, cfg.RequireHandoverSignature && cat.RequiresHandoverSignature, c.Notes);
        if (c.FulfilsRequestId is { } reqId)
        {
            var req = await requests.GetRequiredAsync(reqId, ct);
            if (req.EmployeeId != c.EmployeeId) throw new DomainException("Request belongs to a different employee.", "request_mismatch");
            req.Fulfil(asset.Id, clock.UtcNow);
        }
        return assignment.Id;
    }
}

[RequirePermission(Permissions.Assets.Assign), RequireModule(Modules.Assets)]
public sealed record ReturnAssetCommand(Guid AssetId, DateOnly ReturnedOn, AssetCondition Condition, Guid? SignatureFileId, string? Notes) : ICommand;

internal sealed class ReturnAssetHandler(IRepository<Asset> assets, IAccessService access) : IRequestHandler<ReturnAssetCommand>
{
    public async Task Handle(ReturnAssetCommand c, CancellationToken ct)
    {
        var asset = await assets.FirstOrDefaultAsync(new AssetWithHistorySpec(c.AssetId), ct) ?? throw new NotFoundException("Asset", c.AssetId);
        if (asset.CurrentEmployeeId is { } emp) await access.EnsureCanAccessEmployeeAsync(emp, Permissions.Assets.Assign, ct);
        asset.Return(c.ReturnedOn, c.Condition, c.SignatureFileId, c.Notes);
    }
}

public enum AssetMaintenanceAction { Start, Complete }

[RequirePermission(Permissions.Assets.Manage), RequireModule(Modules.Assets)]
public sealed record AssetMaintenanceCommand(Guid AssetId, AssetMaintenanceAction Action, DateOnly Date, string? Description, string? Vendor, decimal? Cost, string? Resolution,
    AssetCondition? Condition, DateOnly? NextDue) : ICommand;

internal sealed class AssetMaintenanceHandler(IRepository<Asset> assets) : IRequestHandler<AssetMaintenanceCommand>
{
    public async Task Handle(AssetMaintenanceCommand c, CancellationToken ct)
    {
        var asset = await assets.FirstOrDefaultAsync(new AssetWithHistorySpec(c.AssetId), ct) ?? throw new NotFoundException("Asset", c.AssetId);
        if (c.Action == AssetMaintenanceAction.Start)
            asset.SendToMaintenance(c.Date, c.Description ?? throw new DomainException("Description is required.", "description_required"), c.Vendor);
        else
            asset.CompleteMaintenance(c.Date, c.Cost, c.Resolution, c.Condition ?? AssetCondition.Good, c.NextDue);
    }
}

[RequirePermission(Permissions.Assets.Dispose), RequireModule(Modules.Assets)]
public sealed record DisposeAssetCommand(Guid AssetId, DateOnly Date, DisposalMethod Method, decimal? Value) : ICommand;

internal sealed class DisposeAssetHandler(IRepository<Asset> assets) : IRequestHandler<DisposeAssetCommand>
{
    public async Task Handle(DisposeAssetCommand c, CancellationToken ct) => (await assets.GetRequiredAsync(c.AssetId, ct)).Dispose(c.Date, c.Method, c.Value);
}

[RequirePermission(Permissions.Assets.Manage), RequireModule(Modules.Assets)]
public sealed record ReportAssetLostCommand(Guid AssetId, DateOnly Date) : ICommand;

internal sealed class ReportAssetLostHandler(IRepository<Asset> assets) : IRequestHandler<ReportAssetLostCommand>
{
    public async Task Handle(ReportAssetLostCommand c, CancellationToken ct) =>
        (await assets.FirstOrDefaultAsync(new AssetWithHistorySpec(c.AssetId), ct) ?? throw new NotFoundException("Asset", c.AssetId)).ReportLost(c.Date);
}

/// <summary>Bulk register from spreadsheet: Tag, Name, CategoryCode, SerialNumber, Manufacturer, Model, PurchaseDate, PurchaseCost, Currency, WarrantyExpiry.</summary>
[RequirePermission(Permissions.Assets.Manage), RequireModule(Modules.Assets)]
public sealed record ImportAssetsCommand(string FileName, byte[] Content) : ICommand<Payroll.ImportResultDto>;

internal sealed class ImportAssetsHandler(IRepository<Asset> repo, IReadStore db, ISpreadsheetService sheets, ITenantContext tenant, INumberSequenceService sequences)
    : IRequestHandler<ImportAssetsCommand, Payroll.ImportResultDto>
{
    public async Task<Payroll.ImportResultDto> Handle(ImportAssetsCommand c, CancellationToken ct)
    {
        using var stream = new MemoryStream(c.Content);
        var rows = sheets.Read(stream, c.FileName);
        var categories = await db.Query<AssetCategory>().ToDictionaryAsync(x => x.Code, x => x.Id, StringComparer.OrdinalIgnoreCase, ct);
        var existingTags = (await db.Query<Asset>().Select(a => a.Tag).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var imported = 0;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var line = i + 2;
            var name = r.GetValueOrDefault("Name");
            if (string.IsNullOrWhiteSpace(name)) { errors.Add($"Row {line}: name is required."); continue; }
            if (!categories.TryGetValue(r.GetValueOrDefault("CategoryCode") ?? "", out var catId)) { errors.Add($"Row {line}: unknown category."); continue; }
            var tag = r.GetValueOrDefault("Tag");
            tag = string.IsNullOrWhiteSpace(tag) ? await sequences.NextAsync("ASSET", ct) : tag.Trim().ToUpperInvariant();
            if (!existingTags.Add(tag)) { errors.Add($"Row {line}: duplicate tag {tag}."); continue; }
            DateOnly? Date(string key) => DateOnly.TryParse(r.GetValueOrDefault(key), inv, out var d) ? d : null;
            decimal? cost = decimal.TryParse(r.GetValueOrDefault("PurchaseCost"), System.Globalization.NumberStyles.Number, inv, out var v) ? v : null;
            try
            {
                await repo.AddAsync(Asset.Register(tenant.RequireTenantId(), tag, name, catId, r.GetValueOrDefault("SerialNumber"), r.GetValueOrDefault("Manufacturer"),
                    r.GetValueOrDefault("Model"), r.GetValueOrDefault("Vendor"), Date("PurchaseDate"), cost, r.GetValueOrDefault("Currency"), Date("WarrantyExpiry"), null, null), ct);
                imported++;
            }
            catch (DomainException ex) { errors.Add($"Row {line}: {ex.Message}"); }
        }
        return new Payroll.ImportResultDto(imported, errors);
    }
}

// ======================= Requests =======================

[RequirePermission(Permissions.Assets.RequestCreate), RequireModule(Modules.Assets)]
public sealed record CreateAssetRequestCommand(Guid CategoryId, string Justification, DateOnly? NeededBy) : ICommand<Guid>;

public sealed class CreateAssetRequestValidator : AbstractValidator<CreateAssetRequestCommand>
{
    public CreateAssetRequestValidator() => RuleFor(x => x.Justification).NotEmpty().MaximumLength(1000);
}

internal sealed class CreateAssetRequestHandler(IRepository<AssetRequest> repo, IReadStore db, ICurrentUser user, ITenantContext tenant, IWorkflowEngine workflow)
    : IRequestHandler<CreateAssetRequestCommand, Guid>
{
    public async Task<Guid> Handle(CreateAssetRequestCommand c, CancellationToken ct)
    {
        var me = user.RequireEmployeeId();
        var cat = await db.Query<AssetCategory>().FirstOrDefaultAsync(x => x.Id == c.CategoryId && x.IsActive, ct) ?? throw new NotFoundException("AssetCategory", c.CategoryId);
        if (await db.Query<AssetRequest>().AnyAsync(r => r.EmployeeId == me && r.CategoryId == c.CategoryId && r.FulfilledAssetId == null
                && (r.Status == WorkflowStatus.Submitted || r.Status == WorkflowStatus.InProgress || r.Status == WorkflowStatus.Approved), ct))
            throw new ConflictException("You already have an open request for this category.");
        var name = await db.Query<Employee>().Where(e => e.Id == me).Select(e => e.DisplayName).FirstAsync(ct);
        var req = AssetRequest.Create(tenant.RequireTenantId(), me, c.CategoryId, c.Justification, c.NeededBy);
        await repo.AddAsync(req, ct);
        await workflow.SubmitAsync(req, $"{cat.Name.Resolve(user.Culture)} request – {name}", c.Justification, me, ct);
        return req.Id;
    }
}

[Authenticated, RequireModule(Modules.Assets)]
public sealed record ListAssetRequestsQuery(bool Mine, WorkflowStatus? Status, bool PendingFulfilmentOnly = false) : IQuery<IReadOnlyList<AssetRequestDto>>;

internal sealed class ListAssetRequestsHandler(IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<ListAssetRequestsQuery, IReadOnlyList<AssetRequestDto>>
{
    public async Task<IReadOnlyList<AssetRequestDto>> Handle(ListAssetRequestsQuery q, CancellationToken ct)
    {
        var requests = db.Query<AssetRequest>();
        if (q.Mine) { var me = user.RequireEmployeeId(); requests = requests.Where(r => r.EmployeeId == me); }
        else
        {
            await access.EnsurePermissionAsync(Permissions.Assets.Assign, ct);
            var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Assets.Assign, ct);
            requests = requests.Where(r => scoped.Contains(r.EmployeeId));
        }
        if (q.Status is not null) requests = requests.Where(r => r.Status == q.Status);
        if (q.PendingFulfilmentOnly) requests = requests.Where(r => r.Status == WorkflowStatus.Approved && r.FulfilledAssetId == null);
        var rows = await (from r in requests
                          join e in db.Query<Employee>() on r.EmployeeId equals e.Id
                          join c in db.Query<AssetCategory>() on r.CategoryId equals c.Id
                          orderby r.CreatedAt descending
                          select new { r, e.DisplayName, c.Name }).Take(500).ToListAsync(ct);
        return rows.Select(x => new AssetRequestDto(x.r.Id, x.r.EmployeeId, x.DisplayName, x.r.CategoryId, x.Name.Resolve(user.Culture), x.r.Justification, x.r.NeededBy, x.r.Status,
            x.r.WorkflowInstanceId, x.r.FulfilledAssetId, x.r.FulfilledAt, x.r.CreatedAt)).ToList();
    }
}

// ======================= Event handlers =======================

internal sealed class AssetEventHandlers(IReadStore db, INotificationService notifications, IUserDirectory users)
    : INotificationHandler<DomainEventNotification<AssetAssigned>>,
      INotificationHandler<DomainEventNotification<AssetReturned>>,
      INotificationHandler<DomainEventNotification<AssetRequestApproved>>
{
    public Task Handle(DomainEventNotification<AssetAssigned> n, CancellationToken ct) => NotifyAsync(n.Event.TenantId, n.Event.EmployeeId, n.Event.AssetId, "asset.assigned", ct);
    public Task Handle(DomainEventNotification<AssetReturned> n, CancellationToken ct) => NotifyAsync(n.Event.TenantId, n.Event.EmployeeId, n.Event.AssetId, "asset.returned", ct);

    public async Task Handle(DomainEventNotification<AssetRequestApproved> n, CancellationToken ct)
    {
        var user = await users.FindByEmployeeAsync(n.Event.EmployeeId, ct);
        if (user is null) return;
        await notifications.NotifyAsync(new NotificationRequest(n.Event.TenantId, [user.UserId], "asset.request.approved",
            new Dictionary<string, string> { ["employeeName"] = user.DisplayName }, "/me/assets"), ct);
    }

    private async Task NotifyAsync(Guid tenantId, Guid employeeId, Guid assetId, string code, CancellationToken ct)
    {
        var user = await users.FindByEmployeeAsync(employeeId, ct);
        if (user is null) return;
        var asset = await db.Query<Asset>().Where(a => a.Id == assetId).Select(a => new { a.Tag, a.Name }).FirstAsync(ct);
        await notifications.NotifyAsync(new NotificationRequest(tenantId, [user.UserId], code,
            new Dictionary<string, string> { ["employeeName"] = user.DisplayName, ["assetTag"] = asset.Tag, ["assetName"] = asset.Name }, "/me/assets"), ct);
    }
}
