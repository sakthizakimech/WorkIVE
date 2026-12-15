using System.Security.Cryptography;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Files;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Files;

public sealed record StoredFileDto(Guid Id, string FileName, string ContentType, long SizeBytes, string? Category, DateTime CreatedAt);

/// <summary>Stores bytes in the configured storage provider, records metadata and enforces plan storage limits.</summary>
public interface IFileService
{
    Task<StoredFile> SaveAsync(string fileName, string contentType, byte[] content, string? category, string? ownerType, Guid? ownerId, bool isPublic, CancellationToken ct);
    Task<FileDto> ReadAsync(Guid fileId, CancellationToken ct);
}

public sealed class FileService(IFileStorage storage, IRepository<StoredFile> files, IRepository<Tenant> tenants, ITenantContext tenant, ICurrentUser user, IFeatureGate features, IReadStore db)
    : IFileService
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf", "image/png", "image/jpeg", "image/webp", "image/gif", "image/svg+xml", "text/csv", "text/plain",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/vnd.ms-excel",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/msword", "application/zip", "application/json"
    };

    public const long MaxBytes = 25 * 1024 * 1024;

    public async Task<StoredFile> SaveAsync(string fileName, string contentType, byte[] content, string? category, string? ownerType, Guid? ownerId, bool isPublic, CancellationToken ct)
    {
        if (content.Length == 0) throw new DomainException("File is empty.", "empty_file");
        if (content.Length > MaxBytes) throw new DomainException($"Files are limited to {MaxBytes / 1024 / 1024} MB.", "file_too_large");
        if (!AllowedTypes.Contains(contentType)) throw new DomainException($"File type {contentType} is not allowed.", "file_type");
        if (contentType == "image/svg+xml" && System.Text.Encoding.UTF8.GetString(content).Contains("<script", StringComparison.OrdinalIgnoreCase))
            throw new DomainException("SVG files with scripts are not allowed.", "file_type");
        var tenantId = tenant.RequireTenantId();
        await features.EnsureStorageAsync(content.Length, ct);
        using var stream = new MemoryStream(content);
        var key = await storage.SaveAsync(tenantId, category ?? "general", fileName, stream, ct);
        var file = StoredFile.Create(tenantId, fileName, contentType, content.Length, key, Convert.ToHexString(SHA256.HashData(content)), category, ownerType, ownerId, user.UserId, isPublic);
        await files.AddAsync(file, ct);
        (await tenants.GetRequiredAsync(tenantId, ct)).TrackStorage(content.Length);
        return file;
    }

    public async Task<FileDto> ReadAsync(Guid fileId, CancellationToken ct)
    {
        var f = await db.Query<StoredFile>().FirstOrDefaultAsync(x => x.Id == fileId, ct) ?? throw new NotFoundException("File", fileId);
        await using var stream = await storage.OpenAsync(f.StorageKey, ct);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        return new FileDto(ms.ToArray(), f.ContentType, f.FileName);
    }
}

[Authenticated]
public sealed record UploadFileCommand(string FileName, string ContentType, byte[] Content, string? Category, string? OwnerType, Guid? OwnerId, bool IsPublic = false)
    : ICommand<StoredFileDto>;

internal sealed class UploadFileHandler(IFileService files, IAccessService access) : IRequestHandler<UploadFileCommand, StoredFileDto>
{
    public async Task<StoredFileDto> Handle(UploadFileCommand c, CancellationToken ct)
    {
        if (c.IsPublic) await access.EnsurePermissionAsync(Permissions.Settings.BrandingManage, ct); // public files: logos, login backgrounds
        var f = await files.SaveAsync(c.FileName, c.ContentType, c.Content, c.Category, c.OwnerType, c.OwnerId, c.IsPublic, ct);
        return new StoredFileDto(f.Id, f.FileName, f.ContentType, f.SizeBytes, f.Category, f.CreatedAt);
    }
}

/// <summary>Download with ownership-aware authorization.</summary>
[Authenticated]
public sealed record DownloadFileQuery(Guid FileId) : IQuery<FileDto>;

internal sealed class DownloadFileHandler(IFileService files, IReadStore db, ICurrentUser user, IAccessService access) : IRequestHandler<DownloadFileQuery, FileDto>
{
    public async Task<FileDto> Handle(DownloadFileQuery q, CancellationToken ct)
    {
        var f = await db.Query<StoredFile>().FirstOrDefaultAsync(x => x.Id == q.FileId, ct) ?? throw new NotFoundException("File", q.FileId);
        if (!await FileAccess.CanReadAsync(f, user, access, db, ct)) throw new ForbiddenException("You do not have access to this file.");
        return await files.ReadAsync(f.Id, ct);
    }
}

/// <summary>Public files (branding) served without authentication.</summary>
[AllowAnonymousRequest, AllowWithoutTenant]
public sealed record DownloadPublicFileQuery(Guid FileId) : IQuery<FileDto>;

internal sealed class DownloadPublicFileHandler(IFileStorage storage, IReadStore db) : IRequestHandler<DownloadPublicFileQuery, FileDto>
{
    public async Task<FileDto> Handle(DownloadPublicFileQuery q, CancellationToken ct)
    {
        var f = await db.Query<StoredFile>().IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == q.FileId && x.IsPublic && !x.IsDeleted, ct) ?? throw new NotFoundException("File", q.FileId);
        await using var stream = await storage.OpenAsync(f.StorageKey, ct);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        return new FileDto(ms.ToArray(), f.ContentType, f.FileName);
    }
}

[Authenticated]
public sealed record DeleteFileCommand(Guid FileId) : ICommand;

internal sealed class DeleteFileHandler(IRepository<StoredFile> files, IRepository<Tenant> tenants, IFileStorage storage, ICurrentUser user, IAccessService access, IReadStore db)
    : IRequestHandler<DeleteFileCommand>
{
    public async Task Handle(DeleteFileCommand c, CancellationToken ct)
    {
        var f = await files.GetRequiredAsync(c.FileId, ct);
        if (f.UploadedByUserId != user.UserId && !await access.HasPermissionAsync(Permissions.Settings.Manage, ct)) throw new ForbiddenException();
        files.Remove(f);
        (await tenants.GetRequiredAsync(f.TenantId, ct)).TrackStorage(-f.SizeBytes);
        await storage.DeleteAsync(f.StorageKey, ct);
    }
}

internal static class FileAccess
{
    public static async Task<bool> CanReadAsync(StoredFile f, ICurrentUser user, IAccessService access, IReadStore db, CancellationToken ct)
    {
        if (f.IsPublic || f.UploadedByUserId == user.UserId) return true;
        var acc = await access.GetAsync(ct);
        if (acc.IsTenantAdmin) return true;
        if (f.OwnerEntityId is not { } ownerId) return false;
        return f.OwnerEntityType switch
        {
            "Employee" or "EmployeeDocument" or "Contract" => await access.CanAccessEmployeeAsync(ownerId, Permissions.Employees.View, ct),
            "Attendance" => await access.CanAccessEmployeeAsync(ownerId, Permissions.Attendance.View, ct),
            "Asset" => acc.Has(Permissions.Assets.View) || await db.Query<Domain.Assets.Asset>().AnyAsync(a => a.Id == ownerId && a.CurrentEmployeeId == user.EmployeeId, ct),
            "Payslip" => await db.Query<Domain.Payroll.Payslip>().Where(p => p.Id == ownerId).Select(p => p.EmployeeId).FirstOrDefaultAsync(ct) is var emp && emp != Guid.Empty
                         && (emp == user.EmployeeId || await access.CanAccessEmployeeAsync(emp, Permissions.Payroll.View, ct)),
            "ExportJob" => await db.Query<Domain.Reporting.ExportJob>().AnyAsync(j => j.Id == ownerId && j.RequestedByUserId == user.UserId, ct),
            "Workflow" => await db.Query<Domain.Workflow.WorkflowInstance>().AnyAsync(i => i.Id == ownerId && (i.InitiatorUserId == user.UserId || i.Tasks.Any(t => t.AssigneeUserId == user.UserId)), ct),
            "Request" => await db.Query<Domain.Requests.ServiceRequest>().Where(r => r.Id == ownerId).Select(r => (Guid?)r.EmployeeId).FirstOrDefaultAsync(ct) is { } reqEmp
                         && (reqEmp == user.EmployeeId || await db.Query<Domain.Workflow.WorkflowTask>().AnyAsync(t => t.AssigneeUserId == user.UserId
                             && db.Query<Domain.Workflow.WorkflowInstance>().Any(i => i.Id == t.WorkflowInstanceId && i.SubjectId == ownerId), ct)),
            "Letter" => await db.Query<Domain.Requests.LetterRequest>().Where(r => r.Id == ownerId).Select(r => (Guid?)r.EmployeeId).FirstOrDefaultAsync(ct) is { } letterEmp
                        && (letterEmp == user.EmployeeId || await access.CanAccessEmployeeAsync(letterEmp, Permissions.Employees.View, ct)),
            "Privacy" => await db.Query<Domain.Privacy.DataSubjectRequest>().Where(r => r.Id == ownerId).Select(r => (Guid?)r.EmployeeId).FirstOrDefaultAsync(ct) is { } dsrEmp
                         && (dsrEmp == user.EmployeeId || acc.Has(Permissions.Tenant.Privacy)),
            _ => false
        };
    }
}
