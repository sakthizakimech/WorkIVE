using System.Text.Json;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Features.Files;
using HCM.Domain.Common;
using HCM.Domain.Reporting;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Reporting;

public sealed record DatasetFieldDto(string Name, string Label, FieldType Type, bool Groupable, bool Masked, string? Lookup);
public sealed record DatasetDto(string Code, string Name, string Module, IReadOnlyList<DatasetFieldDto> Fields, string? DefaultDateField);
public sealed record ReportListItemDto(Guid Id, string Code, string Name, string Category, string DatasetCode, ReportVisibility Visibility, bool IsStandard, bool IsMine, string? Description);
public sealed record ReportDetailDto(Guid Id, string Code, LocalizedText Name, string Category, string DatasetCode, ReportSpec Spec, ReportVisibility Visibility, bool IsStandard,
    bool CanEdit, IReadOnlyList<string> SharedWithGroups, string? Description);

/// <summary>Datasets the user can report on, with field metadata for the report builder.</summary>
[RequirePermission(Permissions.Reports.View), RequireModule(Modules.Reports)]
public sealed record ListDatasetsQuery : IQuery<IReadOnlyList<DatasetDto>>;

internal sealed class ListDatasetsHandler(IAccessService access, IFeatureGate features, IReadStore db) : IRequestHandler<ListDatasetsQuery, IReadOnlyList<DatasetDto>>
{
    public async Task<IReadOnlyList<DatasetDto>> Handle(ListDatasetsQuery q, CancellationToken ct)
    {
        var result = new List<DatasetDto>();
        // The tenant's dimensions, each as a value field and a parent (roll-up) field on datasets about employees.
        var dimensions = await db.Query<Domain.Organization.Dimension>().Where(d => d.IsActive).OrderBy(d => d.Order).ThenBy(d => d.Code)
            .Select(d => new { d.Code, d.Name }).ToListAsync(ct);
        var dimensionFields = dimensions.SelectMany(d => new[]
        {
            new DatasetFieldDto($"dim_{d.Code}", d.Name.Resolve("en"), FieldType.String, true, false, null),
            new DatasetFieldDto($"dimparent_{d.Code}", $"{d.Name.Resolve("en")} (parent)", FieldType.String, true, false, null)
        }).ToList();
        foreach (var ds in DatasetCatalog.All)
        {
            if (!await access.HasPermissionAsync(ds.Permission, ct) || !await features.IsModuleEnabledAsync(ds.Module, ct)) continue;
            var fields = new List<DatasetFieldDto>();
            foreach (var f in ds.Fields)
                fields.Add(new DatasetFieldDto(f.Name, f.Label, f.Type, f.Groupable, f.MaskCategory is not null && !await access.CanViewFieldAsync(f.MaskCategory, null, ct), f.Lookup));
            if (ds.HasEmployeeColumns) fields.AddRange(dimensionFields);
            result.Add(new DatasetDto(ds.Code, ds.Name, ds.Module, fields, ds.DefaultDateField));
        }
        return result;
    }
}

[RequirePermission(Permissions.Reports.View), RequireModule(Modules.Reports)]
public sealed record ListReportsQuery(string? Category, string? Search) : IQuery<IReadOnlyList<ReportListItemDto>>;

internal sealed class ListReportsHandler(IReadStore db, ICurrentUser user, IAccessService access, IFeatureGate features) : IRequestHandler<ListReportsQuery, IReadOnlyList<ReportListItemDto>>
{
    public async Task<IReadOnlyList<ReportListItemDto>> Handle(ListReportsQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var acc = await access.GetAsync(ct);
        var reports = await db.Query<ReportDefinition>()
            .Where(r => r.TenantId == null || r.OwnerUserId == me || r.Visibility == ReportVisibility.Published || r.Visibility == ReportVisibility.Shared)
            .ToListAsync(ct);
        var visible = new List<ReportListItemDto>();
        foreach (var r in reports)
        {
            if (r.Visibility == ReportVisibility.Shared && r.OwnerUserId != me && !acc.IsTenantAdmin && !r.SharedWithGroups.Intersect(acc.GroupCodes).Any()) continue;
            var ds = DatasetCatalog.Find(r.DatasetCode);
            if (ds is null || !acc.Has(ds.Permission) || !await features.IsModuleEnabledAsync(ds.Module, ct)) continue;
            var name = r.Name.Resolve(user.Culture);
            if (q.Category is not null && r.Category != q.Category) continue;
            if (!string.IsNullOrWhiteSpace(q.Search) && !name.Contains(q.Search, StringComparison.OrdinalIgnoreCase)) continue;
            visible.Add(new ReportListItemDto(r.Id, r.Code, name, r.Category, r.DatasetCode, r.Visibility, r.IsStandard, r.OwnerUserId == me, r.Description));
        }
        return visible.OrderBy(r => r.Category).ThenBy(r => r.Name).ToList();
    }
}

internal static class ReportAccess
{
    public static async Task<ReportDefinition> LoadVisibleAsync(IReadStore db, Guid id, ICurrentUser user, IAccessService access, CancellationToken ct)
    {
        var r = await db.Query<ReportDefinition>().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Report", id);
        var acc = await access.GetAsync(ct);
        var visible = r.TenantId is null || r.OwnerUserId == user.UserId || r.Visibility == ReportVisibility.Published || acc.IsTenantAdmin
                      || (r.Visibility == ReportVisibility.Shared && r.SharedWithGroups.Intersect(acc.GroupCodes).Any());
        if (!visible) throw new ForbiddenException("This report is not shared with you.");
        return r;
    }

    public static bool CanEdit(ReportDefinition r, ICurrentUser user, UserAccess acc) =>
        r.TenantId is not null && (r.OwnerUserId == user.UserId || (r.OwnerUserId is null && acc.Has(Permissions.Reports.Publish)) || acc.IsTenantAdmin);
}

[RequirePermission(Permissions.Reports.View), RequireModule(Modules.Reports)]
public sealed record GetReportQuery(Guid Id) : IQuery<ReportDetailDto>;

internal sealed class GetReportHandler(IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<GetReportQuery, ReportDetailDto>
{
    public async Task<ReportDetailDto> Handle(GetReportQuery q, CancellationToken ct)
    {
        var r = await ReportAccess.LoadVisibleAsync(db, q.Id, user, access, ct);
        var acc = await access.GetAsync(ct);
        return new ReportDetailDto(r.Id, r.Code, r.Name, r.Category, r.DatasetCode, ReportSpec.Parse(r.DefinitionJson), r.Visibility, r.IsStandard, ReportAccess.CanEdit(r, user, acc),
            r.SharedWithGroups, r.Description);
    }
}

/// <summary>Runs a saved report with runtime parameters and optional extra filters (drill-down).</summary>
[RequirePermission(Permissions.Reports.View), RequireModule(Modules.Reports)]
public sealed record RunReportQuery(Guid Id, Dictionary<string, JsonElement>? Parameters, IReadOnlyList<ReportFilter>? ExtraFilters, int Page = 1, int PageSize = 100) : IQuery<ReportResult>;

internal sealed class RunReportHandler(IReadStore db, ICurrentUser user, IAccessService access, IReportEngine engine) : IRequestHandler<RunReportQuery, ReportResult>
{
    public async Task<ReportResult> Handle(RunReportQuery q, CancellationToken ct)
    {
        var r = await ReportAccess.LoadVisibleAsync(db, q.Id, user, access, ct);
        return await engine.RunAsync(r.DatasetCode, ReportSpec.Parse(r.DefinitionJson), new ReportRunOptions(q.Page, q.PageSize, q.ExtraFilters, q.Parameters), ct);
    }
}

/// <summary>Live preview for the report builder (unsaved spec).</summary>
[RequirePermission(Permissions.Reports.Build), RequireModule(Modules.Reports)]
public sealed record PreviewReportQuery(string DatasetCode, ReportSpec Spec, Dictionary<string, JsonElement>? Parameters, int PageSize = 50) : IQuery<ReportResult>;

internal sealed class PreviewReportHandler(IReportEngine engine) : IRequestHandler<PreviewReportQuery, ReportResult>
{
    public Task<ReportResult> Handle(PreviewReportQuery q, CancellationToken ct) => engine.RunAsync(q.DatasetCode, q.Spec, new ReportRunOptions(1, q.PageSize, null, q.Parameters), ct);
}

[RequirePermission(Permissions.Reports.Build), RequireModule(Modules.Reports)]
public sealed record SaveReportCommand(Guid? Id, string? Code, LocalizedText Name, string Category, string DatasetCode, ReportSpec Spec, string? Description) : ICommand<Guid>;

public sealed class SaveReportValidator : AbstractValidator<SaveReportCommand>
{
    public SaveReportValidator()
    {
        RuleFor(x => x.Name).Must(n => n.Values.Any(v => !string.IsNullOrWhiteSpace(v))).WithMessage("Name is required.");
        RuleFor(x => x.Category).NotEmpty().MaximumLength(100);
        RuleFor(x => x.DatasetCode).Must(c => DatasetCatalog.Find(c) is not null).WithMessage("Unknown dataset.");
        RuleFor(x => x.Spec.Columns).NotEmpty();
        RuleFor(x => x).Must(x => DatasetCatalog.Find(x.DatasetCode) is not { } ds
                || x.Spec.Columns.All(c => ds.Field(c.Field) is not null) && (x.Spec.Filters ?? []).All(f => ds.Field(f.Field) is not null) && (x.Spec.GroupBy ?? []).All(g => ds.Field(g) is not null))
            .WithMessage("The report references fields that do not exist in the dataset.");
    }
}

internal sealed class SaveReportHandler(IRepository<ReportDefinition> repo, IReadStore db, ICurrentUser user, IAccessService access, ITenantContext tenant)
    : IRequestHandler<SaveReportCommand, Guid>
{
    public async Task<Guid> Handle(SaveReportCommand c, CancellationToken ct)
    {
        await access.EnsurePermissionAsync(DatasetCatalog.Get(c.DatasetCode).Permission, ct);
        var json = c.Spec.ToJson();
        if (c.Id is { } id)
        {
            var existing = await repo.GetRequiredAsync(id, ct);
            if (!ReportAccess.CanEdit(existing, user, await access.GetAsync(ct))) throw new ForbiddenException("You cannot edit this report; save a copy instead.");
            if (existing.DatasetCode != c.DatasetCode) throw new DomainException("The dataset of a saved report cannot be changed.", "dataset_change");
            existing.Update(c.Name, c.Category, json, c.Description);
            return existing.Id;
        }
        var code = string.IsNullOrWhiteSpace(c.Code) ? $"custom.{Guid.CreateVersion7():N}"[..30] : c.Code.Trim().ToLowerInvariant();
        if (await db.Query<ReportDefinition>().AnyAsync(r => r.Code == code && r.TenantId != null, ct)) throw new ConflictException($"Report code {code} already exists.");
        var report = ReportDefinition.Create(tenant.RequireTenantId(), code, c.Name, c.Category, c.DatasetCode, json, user.RequireUserId(), false, c.Description);
        await repo.AddAsync(report, ct);
        return report.Id;
    }
}

[RequirePermission(Permissions.Reports.Build), RequireModule(Modules.Reports)]
public sealed record SaveReportAsCommand(Guid SourceId, LocalizedText Name) : ICommand<Guid>;

internal sealed class SaveReportAsHandler(IRepository<ReportDefinition> repo, IReadStore db, ICurrentUser user, IAccessService access, ITenantContext tenant)
    : IRequestHandler<SaveReportAsCommand, Guid>
{
    public async Task<Guid> Handle(SaveReportAsCommand c, CancellationToken ct)
    {
        var source = await ReportAccess.LoadVisibleAsync(db, c.SourceId, user, access, ct);
        var copy = source.SaveAs(tenant.RequireTenantId(), user.RequireUserId(), $"{source.Code}.{Guid.CreateVersion7():N}"[..Math.Min(90, source.Code.Length + 33)], c.Name);
        await repo.AddAsync(copy, ct);
        return copy.Id;
    }
}

[RequirePermission(Permissions.Reports.Build), RequireModule(Modules.Reports)]
public sealed record SetReportVisibilityCommand(Guid Id, ReportVisibility Visibility, IReadOnlyList<string> Groups) : ICommand;

internal sealed class SetReportVisibilityHandler(IRepository<ReportDefinition> repo, ICurrentUser user, IAccessService access) : IRequestHandler<SetReportVisibilityCommand>
{
    public async Task Handle(SetReportVisibilityCommand c, CancellationToken ct)
    {
        var r = await repo.GetRequiredAsync(c.Id, ct);
        var acc = await access.GetAsync(ct);
        if (!ReportAccess.CanEdit(r, user, acc)) throw new ForbiddenException();
        if (c.Visibility == ReportVisibility.Published && !acc.Has(Permissions.Reports.Publish)) throw new ForbiddenException("Publishing reports requires the publish permission.");
        r.SetVisibility(c.Visibility, c.Groups);
    }
}

[RequirePermission(Permissions.Reports.Build), RequireModule(Modules.Reports)]
public sealed record DeleteReportCommand(Guid Id) : ICommand;

internal sealed class DeleteReportHandler(IRepository<ReportDefinition> repo, IRepository<ReportSubscription> subs, ICurrentUser user, IAccessService access, IBackgroundJobs jobs)
    : IRequestHandler<DeleteReportCommand>
{
    public async Task Handle(DeleteReportCommand c, CancellationToken ct)
    {
        var r = await repo.GetRequiredAsync(c.Id, ct);
        if (r.IsStandard || !ReportAccess.CanEdit(r, user, await access.GetAsync(ct))) throw new ForbiddenException("This report cannot be deleted.");
        foreach (var s in await subs.ListAsync(new AdHocSpecification<ReportSubscription>(x => x.ReportId == r.Id), ct))
        {
            subs.Remove(s);
            jobs.RemoveRecurring(ReportSubscriptionRunner.JobId(s.Id));
        }
        repo.Remove(r);
    }
}

// ---------- Export ----------

/// <summary>Synchronous export for up to <see cref="SyncLimit"/> rows; larger exports should be queued.</summary>
[RequirePermission(Permissions.Reports.Export), RequireModule(Modules.Reports)]
public sealed record ExportReportQuery(Guid Id, ExportFormat Format, Dictionary<string, JsonElement>? Parameters) : IQuery<FileDto>
{
    public const int SyncLimit = 10_000;
}

internal sealed class ExportReportHandler(IReadStore db, ICurrentUser user, IAccessService access, IReportEngine engine, IExportService exporter) : IRequestHandler<ExportReportQuery, FileDto>
{
    public async Task<FileDto> Handle(ExportReportQuery q, CancellationToken ct)
    {
        var r = await ReportAccess.LoadVisibleAsync(db, q.Id, user, access, ct);
        var spec = ReportSpec.Parse(r.DefinitionJson) with { Limit = ExportReportQuery.SyncLimit };
        var result = await engine.RunAsync(r.DatasetCode, spec, new ReportRunOptions(Parameters: q.Parameters, AllRows: true), ct);
        if (result.HasMore) throw new DomainException($"More than {ExportReportQuery.SyncLimit:N0} rows; use background export.", "export_too_large");
        var (content, type, name) = await exporter.ExportAsync(r.Name.Resolve(user.Culture), result, q.Format, ct);
        return new FileDto(content, type, name);
    }
}

public sealed record ExportJobDto(Guid Id, string ReportCode, ExportFormat Format, ExportJobStatus Status, Guid? ResultFileId, int? RowCount, string? Error, DateTime CreatedAt, DateTime? CompletedAt);

[RequirePermission(Permissions.Reports.Export), RequireModule(Modules.Reports)]
public sealed record QueueReportExportCommand(Guid Id, ExportFormat Format, Dictionary<string, JsonElement>? Parameters) : ICommand<Guid>;

internal sealed class QueueReportExportHandler(IRepository<ExportJob> jobs, IReadStore db, ICurrentUser user, IAccessService access, ITenantContext tenant, IBackgroundJobs background)
    : IRequestHandler<QueueReportExportCommand, Guid>
{
    public async Task<Guid> Handle(QueueReportExportCommand c, CancellationToken ct)
    {
        var r = await ReportAccess.LoadVisibleAsync(db, c.Id, user, access, ct);
        var tenantId = tenant.RequireTenantId();
        var job = ExportJob.Queue(tenantId, user.RequireUserId(), r.Id.ToString(), c.Format, JsonSerializer.Serialize(c.Parameters ?? [], ReportSpec.Json));
        await jobs.AddAsync(job, ct);
        background.Enqueue<ReportExportRunner>(x => x.RunAsync(tenantId, job.Id, CancellationToken.None));
        return job.Id;
    }
}

[Authenticated, RequireModule(Modules.Reports)]
public sealed record GetMyExportJobsQuery : IQuery<IReadOnlyList<ExportJobDto>>;

internal sealed class GetMyExportJobsHandler(IReadStore db, ICurrentUser user) : IRequestHandler<GetMyExportJobsQuery, IReadOnlyList<ExportJobDto>>
{
    public async Task<IReadOnlyList<ExportJobDto>> Handle(GetMyExportJobsQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        return await db.Query<ExportJob>().Where(j => j.RequestedByUserId == me).OrderByDescending(j => j.CreatedAt).Take(50)
            .Select(j => new ExportJobDto(j.Id, j.ReportCode, j.Format, j.Status, j.ResultFileId, j.RowCount, j.Error, j.CreatedAt, j.CompletedAt)).ToListAsync(ct);
    }
}

/// <summary>Background export (Hangfire). Runs as the requesting user so data scope and masking still apply.</summary>
public sealed class ReportExportRunner(
    ITenantContext tenant, ICurrentUser currentUser, IUserDirectory users, IRepository<ExportJob> jobs, IReadStore db, IReportEngine engine, IExportService exporter,
    IFileService files, IUnitOfWork uow, IClock clock, ILogger<ReportExportRunner> logger)
{
    public async Task RunAsync(Guid tenantId, Guid jobId, CancellationToken ct)
    {
        using var scope = tenant.BeginScope(tenantId);
        var job = await jobs.GetRequiredAsync(jobId, ct);
        var u = await users.GetAsync(job.RequestedByUserId, ct);
        if (u is null) { job.Fail("Requesting user no longer exists.", clock.UtcNow); await uow.SaveChangesAsync(ct); return; }
        using var runAs = currentUser.RunAs(u.UserId, u.EmployeeId, u.DisplayName, u.Culture, u.IsTenantAdmin);
        job.Start();
        await uow.SaveChangesAsync(ct);
        try
        {
            var report = await db.Query<ReportDefinition>().FirstAsync(r => r.Id == Guid.Parse(job.ReportCode), ct);
            var parameters = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(job.ParametersJson, ReportSpec.Json);
            var result = await engine.RunAsync(report.DatasetCode, ReportSpec.Parse(report.DefinitionJson) with { Limit = ReportEngine.MaxRows },
                new ReportRunOptions(Parameters: parameters, AllRows: true), ct);
            var (content, type, name) = await exporter.ExportAsync(report.Name.Resolve(u.Culture), result, job.Format, ct);
            var file = await files.SaveAsync(name, type, content, "exports", "ExportJob", job.Id, false, ct);
            job.Complete(file.Id, result.Rows.Count, clock.UtcNow);
        }
        catch (Exception ex) when (ex is DomainException or InvalidOperationException or FormatException)
        {
            logger.LogWarning(ex, "Export job {JobId} failed", jobId);
            job.Fail(ex.Message, clock.UtcNow);
        }
        await uow.SaveChangesAsync(ct);
    }
}

// ---------- Subscriptions ----------

public sealed record ReportSubscriptionDto(Guid Id, Guid ReportId, string ReportName, string CronExpression, string TimeZone, ExportFormat Format, IReadOnlyList<string> Recipients,
    bool IsActive, DateTime? LastRunAt, string? LastError);

[RequirePermission(Permissions.Reports.Schedule), RequireModule(Modules.Reports)]
public sealed record ListReportSubscriptionsQuery : IQuery<IReadOnlyList<ReportSubscriptionDto>>;

internal sealed class ListReportSubscriptionsHandler(IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<ListReportSubscriptionsQuery, IReadOnlyList<ReportSubscriptionDto>>
{
    public async Task<IReadOnlyList<ReportSubscriptionDto>> Handle(ListReportSubscriptionsQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var admin = (await access.GetAsync(ct)).IsTenantAdmin;
        var rows = await (from s in db.Query<ReportSubscription>()
                          join r in db.Query<ReportDefinition>() on s.ReportId equals r.Id
                          where admin || s.OwnerUserId == me
                          select new { s, r.Name }).ToListAsync(ct);
        return rows.Select(x => new ReportSubscriptionDto(x.s.Id, x.s.ReportId, x.Name.Resolve(user.Culture), x.s.CronExpression, x.s.TimeZone, x.s.Format, x.s.Recipients, x.s.IsActive,
            x.s.LastRunAt, x.s.LastError)).ToList();
    }
}

[RequirePermission(Permissions.Reports.Schedule), RequireModule(Modules.Reports)]
public sealed record CreateReportSubscriptionCommand(Guid ReportId, string CronExpression, string TimeZone, ExportFormat Format, IReadOnlyList<string> Recipients,
    Dictionary<string, JsonElement>? Parameters) : ICommand<Guid>;

public sealed class CreateReportSubscriptionValidator : AbstractValidator<CreateReportSubscriptionCommand>
{
    public CreateReportSubscriptionValidator()
    {
        RuleFor(x => x.Recipients).NotEmpty();
        RuleForEach(x => x.Recipients).EmailAddress();
        RuleFor(x => x.CronExpression).Must(c => c.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 5).WithMessage("Use a 5-field cron expression.");
        // Prevent more than hourly schedules.
        RuleFor(x => x.CronExpression).Must(c => !c.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0].Contains('*')).WithMessage("Schedules may run at most once per hour.");
    }
}

internal sealed class CreateReportSubscriptionHandler(IRepository<ReportSubscription> repo, IReadStore db, ICurrentUser user, IAccessService access, ITenantContext tenant, IBackgroundJobs jobs)
    : IRequestHandler<CreateReportSubscriptionCommand, Guid>
{
    public async Task<Guid> Handle(CreateReportSubscriptionCommand c, CancellationToken ct)
    {
        await ReportAccess.LoadVisibleAsync(db, c.ReportId, user, access, ct);
        var tenantId = tenant.RequireTenantId();
        var sub = ReportSubscription.Create(tenantId, c.ReportId, user.RequireUserId(), c.CronExpression, c.TimeZone, c.Format, c.Recipients,
            c.Parameters is null ? null : JsonSerializer.Serialize(c.Parameters, ReportSpec.Json));
        await repo.AddAsync(sub, ct);
        jobs.Recurring<ReportSubscriptionRunner>(ReportSubscriptionRunner.JobId(sub.Id), x => x.RunAsync(tenantId, sub.Id, CancellationToken.None), c.CronExpression, c.TimeZone);
        return sub.Id;
    }
}

[RequirePermission(Permissions.Reports.Schedule), RequireModule(Modules.Reports)]
public sealed record ToggleReportSubscriptionCommand(Guid Id, bool Active, bool Delete = false) : ICommand;

internal sealed class ToggleReportSubscriptionHandler(IRepository<ReportSubscription> repo, ICurrentUser user, IAccessService access, ITenantContext tenant, IBackgroundJobs jobs)
    : IRequestHandler<ToggleReportSubscriptionCommand>
{
    public async Task Handle(ToggleReportSubscriptionCommand c, CancellationToken ct)
    {
        var s = await repo.GetRequiredAsync(c.Id, ct);
        if (s.OwnerUserId != user.UserId && !(await access.GetAsync(ct)).IsTenantAdmin) throw new ForbiddenException();
        var tenantId = tenant.RequireTenantId();
        if (c.Delete || !c.Active) jobs.RemoveRecurring(ReportSubscriptionRunner.JobId(s.Id));
        else jobs.Recurring<ReportSubscriptionRunner>(ReportSubscriptionRunner.JobId(s.Id), x => x.RunAsync(tenantId, s.Id, CancellationToken.None), s.CronExpression, s.TimeZone);
        if (c.Delete) repo.Remove(s); else s.SetActive(c.Active);
    }
}

/// <summary>Executes a subscription: runs the report as its owner and emails the export to recipients.</summary>
public sealed class ReportSubscriptionRunner(
    ITenantContext tenant, ICurrentUser currentUser, IUserDirectory users, IRepository<ReportSubscription> subs, IReadStore db, IReportEngine engine, IExportService exporter,
    IEmailSender email, IUnitOfWork uow, IClock clock, ILogger<ReportSubscriptionRunner> logger)
{
    public static string JobId(Guid subscriptionId) => $"report-sub:{subscriptionId:N}";

    public async Task RunAsync(Guid tenantId, Guid subscriptionId, CancellationToken ct)
    {
        using var scope = tenant.BeginScope(tenantId);
        var sub = await subs.GetByIdAsync(subscriptionId, ct);
        if (sub is null || !sub.IsActive) return;
        var owner = await users.GetAsync(sub.OwnerUserId, ct);
        if (owner is null || !owner.IsActive) { sub.RecordRun(clock.UtcNow, "Owner is inactive."); sub.SetActive(false); await uow.SaveChangesAsync(ct); return; }
        using var runAs = currentUser.RunAs(owner.UserId, owner.EmployeeId, owner.DisplayName, owner.Culture, owner.IsTenantAdmin);
        try
        {
            var report = await db.Query<ReportDefinition>().FirstAsync(r => r.Id == sub.ReportId, ct);
            var parameters = sub.ParametersJson is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(sub.ParametersJson, ReportSpec.Json);
            var result = await engine.RunAsync(report.DatasetCode, ReportSpec.Parse(report.DefinitionJson) with { Limit = ExportReportQuery.SyncLimit },
                new ReportRunOptions(Parameters: parameters, AllRows: true), ct);
            var title = report.Name.Resolve(owner.Culture);
            var (content, type, name) = await exporter.ExportAsync(title, result, sub.Format, ct);
            await email.SendAsync(new EmailMessage(sub.Recipients, $"Scheduled report: {title}",
                $"<p>Please find attached <b>{System.Net.WebUtility.HtmlEncode(title)}</b> ({result.Rows.Count:N0} rows) generated {clock.UtcNow:yyyy-MM-dd HH:mm} UTC.</p>",
                [new EmailAttachment(name, type, content)]), ct);
            sub.RecordRun(clock.UtcNow, null);
        }
        catch (Exception ex) when (ex is DomainException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Report subscription {SubscriptionId} failed", subscriptionId);
            sub.RecordRun(clock.UtcNow, ex.Message);
        }
        await uow.SaveChangesAsync(ct);
    }
}
