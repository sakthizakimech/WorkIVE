using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Application.Features.Files;
using HCM.Application.Features.Payroll;
using HCM.Domain.Assets;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Files;
using HCM.Domain.Leave;
using HCM.Domain.Payroll;
using HCM.Domain.Privacy;
using HCM.Domain.Requests;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Application.Features.Privacy;

public sealed record ConsentDto(Guid Id, string Purpose, string PolicyVersion, DateTime GrantedAt, DateTime? WithdrawnAt);
public sealed record ConsentStatusDto(string CurrentPolicyVersion, bool RequiresConsent, IReadOnlyList<ConsentDto> Consents);

public sealed record DataSubjectRequestDto(Guid Id, Guid EmployeeId, string EmployeeName, DataSubjectRequestType Type, DataSubjectRequestStatus Status, string? Notes,
    Guid? ResultFileId, DateTime RequestedAt, DateTime DueAt, DateTime? CompletedAt, bool IsOverdue);

public static class ConsentPurposes
{
    public const string PrivacyPolicy = "privacy_policy";
    public const string Biometrics = "biometrics";
    public const string Geolocation = "geolocation";
    public const string Marketing = "marketing";
    public static readonly string[] All = [PrivacyPolicy, Biometrics, Geolocation, Marketing];
}

// ======================= Consent =======================

[Authenticated]
public sealed record GetMyConsentStatusQuery : IQuery<ConsentStatusDto>;

internal sealed class GetMyConsentStatusHandler(IReadStore db, ICurrentUser user, ISettingsProvider<PrivacySettings> settings) : IRequestHandler<GetMyConsentStatusQuery, ConsentStatusDto>
{
    public async Task<ConsentStatusDto> Handle(GetMyConsentStatusQuery q, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var s = await settings.GetAsync(null, ct);
        var list = await db.Query<ConsentRecord>().Where(c => c.UserId == me).OrderByDescending(c => c.GrantedAt)
            .Select(c => new ConsentDto(c.Id, c.Purpose, c.PolicyVersion, c.GrantedAt, c.WithdrawnAt)).ToListAsync(ct);
        var accepted = list.Any(c => c.Purpose == ConsentPurposes.PrivacyPolicy && c.PolicyVersion == s.PrivacyPolicyVersion && c.WithdrawnAt == null);
        return new ConsentStatusDto(s.PrivacyPolicyVersion, s.RequireConsentOnLogin && !accepted, list);
    }
}

[Authenticated]
public sealed record GrantConsentCommand(string Purpose) : ICommand<Guid>;

public sealed class GrantConsentValidator : AbstractValidator<GrantConsentCommand>
{
    public GrantConsentValidator() => RuleFor(x => x.Purpose).Must(p => ConsentPurposes.All.Contains(p)).WithMessage("Unknown consent purpose.");
}

internal sealed class GrantConsentHandler(IRepository<ConsentRecord> repo, IReadStore db, ICurrentUser user, ITenantContext tenant, IClock clock, ISettingsProvider<PrivacySettings> settings)
    : IRequestHandler<GrantConsentCommand, Guid>
{
    public async Task<Guid> Handle(GrantConsentCommand c, CancellationToken ct)
    {
        var me = user.RequireUserId();
        var version = (await settings.GetAsync(null, ct)).PrivacyPolicyVersion;
        var existing = await db.Query<ConsentRecord>().Where(x => x.UserId == me && x.Purpose == c.Purpose && x.PolicyVersion == version && x.WithdrawnAt == null)
            .Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (existing is { } id) return id;
        var record = ConsentRecord.Grant(tenant.RequireTenantId(), me, c.Purpose, version, clock.UtcNow, user.IpAddress);
        await repo.AddAsync(record, ct);
        return record.Id;
    }
}

[Authenticated]
public sealed record WithdrawConsentCommand(string Purpose) : ICommand;

internal sealed class WithdrawConsentHandler(IReadStore db, ICurrentUser user, IClock clock) : IRequestHandler<WithdrawConsentCommand>
{
    public async Task Handle(WithdrawConsentCommand c, CancellationToken ct)
    {
        if (c.Purpose == ConsentPurposes.PrivacyPolicy)
            throw new DomainException("The privacy policy consent cannot be withdrawn while employed; raise an erasure request instead.", "consent_required");
        var me = user.RequireUserId();
        var active = await db.Query<ConsentRecord>().AsTracking().Where(x => x.UserId == me && x.Purpose == c.Purpose && x.WithdrawnAt == null).ToListAsync(ct);
        foreach (var r in active) r.Withdraw(clock.UtcNow);
    }
}

// ======================= Data subject requests =======================

[Authenticated]
public sealed record CreateDataSubjectRequestCommand(DataSubjectRequestType Type, string? Notes, Guid? EmployeeId = null) : ICommand<Guid>;

public sealed class CreateDataSubjectRequestValidator : AbstractValidator<CreateDataSubjectRequestCommand>
{
    public CreateDataSubjectRequestValidator()
    {
        RuleFor(x => x.Notes).MaximumLength(2000);
        RuleFor(x => x.Notes).NotEmpty().When(x => x.Type == DataSubjectRequestType.Rectification).WithMessage("Describe what needs to be corrected.");
    }
}

internal sealed class CreateDataSubjectRequestHandler(IRepository<DataSubjectRequest> repo, IReadStore db, ICurrentUser user, IAccessService access, ITenantContext tenant, IClock clock,
    IBackgroundJobs jobs, IUserDirectory users, INotificationService notifications) : IRequestHandler<CreateDataSubjectRequestCommand, Guid>
{
    public async Task<Guid> Handle(CreateDataSubjectRequestCommand c, CancellationToken ct)
    {
        Guid employeeId;
        if (c.EmployeeId is { } other && other != user.EmployeeId)
        {
            await access.EnsurePermissionAsync(Permissions.Tenant.Privacy, ct);
            employeeId = other;
        }
        else employeeId = user.RequireEmployeeId();
        if (!await db.Query<Employee>().AnyAsync(e => e.Id == employeeId, ct)) throw new NotFoundException("Employee", employeeId);
        if (await db.Query<DataSubjectRequest>().AnyAsync(r => r.EmployeeId == employeeId && r.Type == c.Type
                && (r.RequestStatus == DataSubjectRequestStatus.Pending || r.RequestStatus == DataSubjectRequestStatus.InProgress), ct))
            throw new ConflictException("An open request of this type already exists.");
        var tenantId = tenant.RequireTenantId();
        var dsr = DataSubjectRequest.Create(tenantId, employeeId, c.Type, c.Notes?.Trim(), clock.UtcNow);
        await repo.AddAsync(dsr, ct);
        // Exports are self-service and run automatically; erasure/rectification need a privacy officer.
        if (c.Type == DataSubjectRequestType.Export)
        {
            dsr.Start();
            jobs.Enqueue<PersonalDataExporter>(x => x.RunAsync(tenantId, dsr.Id, CancellationToken.None));
        }
        else
        {
            var officers = await db.Query<UserGroupMember>()
                .Where(m => db.Query<UserGroup>().Any(g => g.Id == m.UserGroupId && g.Permissions.Any(p => p.PermissionCode == Permissions.Tenant.Privacy)))
                .Select(m => m.UserId).Distinct().Take(50).ToListAsync(ct);
            if (officers.Count > 0)
                await notifications.NotifyAsync(new NotificationRequest(tenantId, officers, "privacy.request.created",
                    new Dictionary<string, string> { ["type"] = c.Type.ToString(), ["due"] = dsr.DueAt.ToString("yyyy-MM-dd") }, "/admin/privacy"), ct);
        }
        return dsr.Id;
    }
}

[Authenticated]
public sealed record ListDataSubjectRequestsQuery(bool Mine, DataSubjectRequestStatus? Status, int Page = 1, int PageSize = 25) : IQuery<PagedResult<DataSubjectRequestDto>>;

internal sealed class ListDataSubjectRequestsHandler(IReadStore db, ICurrentUser user, IAccessService access, IClock clock)
    : IRequestHandler<ListDataSubjectRequestsQuery, PagedResult<DataSubjectRequestDto>>
{
    public async Task<PagedResult<DataSubjectRequestDto>> Handle(ListDataSubjectRequestsQuery q, CancellationToken ct)
    {
        var requests = db.Query<DataSubjectRequest>();
        if (q.Mine) { var me = user.RequireEmployeeId(); requests = requests.Where(r => r.EmployeeId == me); }
        else await access.EnsurePermissionAsync(Permissions.Tenant.Privacy, ct);
        if (q.Status is { } s) requests = requests.Where(r => r.RequestStatus == s);
        var joined = from r in requests join e in db.QueryIncludingDeleted<Employee>() on r.EmployeeId equals e.Id select new { r, e.DisplayName };
        var total = await joined.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var now = clock.UtcNow;
        var page = await joined.OrderByDescending(x => x.r.RequestedAt).Skip((Math.Max(q.Page, 1) - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<DataSubjectRequestDto>(page.Select(x => new DataSubjectRequestDto(x.r.Id, x.r.EmployeeId, x.DisplayName, x.r.Type, x.r.RequestStatus, x.r.Notes,
            x.r.ResultFileId, x.r.RequestedAt, x.r.DueAt, x.r.CompletedAt,
            x.r.RequestStatus is DataSubjectRequestStatus.Pending or DataSubjectRequestStatus.InProgress && x.r.DueAt < now)).ToList(), total, Math.Max(q.Page, 1), size);
    }
}

public enum DataSubjectDecision { Complete = 0, Reject = 1 }

/// <summary>Privacy officer processes a request: erasure anonymises the employee; rectification/erasure can be rejected with a legal reason.</summary>
[RequirePermission(Permissions.Tenant.Privacy)]
public sealed record ProcessDataSubjectRequestCommand(Guid Id, DataSubjectDecision Decision, string? Reason) : ICommand;

public sealed class ProcessDataSubjectRequestValidator : AbstractValidator<ProcessDataSubjectRequestCommand>
{
    public ProcessDataSubjectRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(2000).When(x => x.Decision == DataSubjectDecision.Reject);
}

internal sealed class ProcessDataSubjectRequestHandler(IRepository<DataSubjectRequest> repo, EmployeeEraser eraser, IClock clock, IBackgroundJobs jobs, IUserDirectory users,
    INotificationService notifications) : IRequestHandler<ProcessDataSubjectRequestCommand>
{
    public async Task Handle(ProcessDataSubjectRequestCommand c, CancellationToken ct)
    {
        var r = await repo.GetRequiredAsync(c.Id, ct);
        if (r.RequestStatus is DataSubjectRequestStatus.Completed or DataSubjectRequestStatus.Rejected) throw new ConflictException("This request is already closed.");
        var user = await users.FindByEmployeeAsync(r.EmployeeId, ct);
        if (c.Decision == DataSubjectDecision.Reject)
        {
            r.Reject(c.Reason!.Trim(), clock.UtcNow);
        }
        else switch (r.Type)
        {
            case DataSubjectRequestType.Export:
                r.Start();
                jobs.Enqueue<PersonalDataExporter>(x => x.RunAsync(r.TenantId, r.Id, CancellationToken.None));
                return;
            case DataSubjectRequestType.Erasure:
                await eraser.EraseAsync(r.EmployeeId, ct);
                r.Complete(null, clock.UtcNow);
                break;
            default:
                r.Complete(null, clock.UtcNow); // rectification is applied through the normal employee edit screens
                break;
        }
        if (user is not null && r.Type != DataSubjectRequestType.Erasure)
            await notifications.NotifyAsync(new NotificationRequest(r.TenantId, [user.UserId], "privacy.request.closed",
                new Dictionary<string, string> { ["type"] = r.Type.ToString(), ["status"] = r.RequestStatus.ToString(), ["reason"] = r.Notes ?? "" }, "/me/privacy"), ct);
    }
}

/// <summary>Anonymises an employee everywhere personal data is copied (payslips, audit snapshots) and disables the linked login.</summary>
public sealed class EmployeeEraser(IRepository<Employee> employees, IReadStore db, IUserAdminService userAdmin, IDataRetentionStore retention, IClock clock,
    IRepository<StoredFile> files, IRepository<Tenant> tenants, IFileStorage storage)
{
    public async Task EraseAsync(Guid employeeId, CancellationToken ct)
    {
        var e = await employees.GetRequiredAsync(employeeId, ct);
        if (await db.Query<AssetAssignment>().AnyAsync(a => a.EmployeeId == employeeId && a.ReturnedOn == null, ct))
            throw new DomainException("The employee still holds company assets.", "assets_outstanding");
        if (!e.IsFinalSettlementDone && await db.Query<PayrollRun>().AnyAsync(r => r.RunStatus != PayrollRunStatus.Locked && r.RunStatus != PayrollRunStatus.Published
                && r.RunStatus != PayrollRunStatus.Cancelled && r.Payslips.Any(p => p.EmployeeId == employeeId), ct))
            throw new DomainException("The employee is part of an open payroll run.", "payroll_open");
        var userId = e.UserId;
        var personalFiles = await PersonalFilesAsync(e, ct);
        e.Anonymize(clock.UtcNow);
        var placeholder = e.DisplayName;
        var slips = await db.Query<Payslip>().AsTracking().Where(p => p.EmployeeId == employeeId).ToListAsync(ct);
        foreach (var s in slips) s.Anonymize(placeholder);
        await retention.ScrubAuditForEntityAsync(e.TenantId, nameof(Employee), employeeId.ToString(), ct);
        if (userId is { } uid) await userAdmin.DeactivateAndScrubAsync(uid, ct);
        foreach (var f in personalFiles)
        {
            files.Remove(f);
            (await tenants.GetRequiredAsync(f.TenantId, ct)).TrackStorage(-f.SizeBytes);
            await storage.DeleteAsync(f.StorageKey, ct);
        }
    }

    /// <summary>
    /// The person's own files: photo, identity documents, contracts, check-in selfies, letters, attachments to their requests and earlier
    /// data exports. Payslip files and signed asset handovers stay: they are business records with their own retention period.
    /// </summary>
    private async Task<IReadOnlyList<StoredFile>> PersonalFilesAsync(Employee e, CancellationToken ct)
    {
        var id = e.Id;
        var owners = new List<Guid> { id };
        owners.AddRange(e.Documents.Select(d => d.Id));
        owners.AddRange(e.Contracts.Select(c => c.Id));
        owners.AddRange(await db.Query<DataSubjectRequest>().Where(r => r.EmployeeId == id).Select(r => r.Id).ToListAsync(ct));
        owners.AddRange(await db.Query<LetterRequest>().Where(r => r.EmployeeId == id).Select(r => r.Id).ToListAsync(ct));
        var linked = e.Documents.Select(d => d.FileId).Concat(e.Contracts.Select(c => c.DocumentFileId)).OfType<Guid>().ToList();
        linked.AddRange(await (from p in db.Query<AttendancePunch>() join r in db.Query<AttendanceRecord>() on p.AttendanceRecordId equals r.Id
                               where r.EmployeeId == id && p.SelfieFileId != null select p.SelfieFileId!.Value).ToListAsync(ct));
        linked.AddRange(await db.Query<LeaveRequest>().Where(r => r.EmployeeId == id && r.AttachmentFileId != null).Select(r => r.AttachmentFileId!.Value).ToListAsync(ct));
        linked.AddRange((await db.Query<ServiceRequest>().Where(r => r.EmployeeId == id).Select(r => r.AttachmentFileIds).ToListAsync(ct)).SelectMany(x => x));
        return await files.ListAsync(new AdHocSpecification<StoredFile>(f => (f.OwnerEntityId != null && owners.Contains(f.OwnerEntityId.Value)) || linked.Contains(f.Id)), ct);
    }
}

/// <summary>Builds the machine-readable (JSON) copy of everything held about an employee (GDPR Art. 15/20).</summary>
public sealed class PersonalDataExporter(IRepository<DataSubjectRequest> requests, IReadStore db, ITenantContext tenant, IFileService files, IFieldEncryptor encryptor,
    IUnitOfWork uow, IClock clock, IUserDirectory users, INotificationService notifications)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, ReferenceHandler = ReferenceHandler.IgnoreCycles, Converters = { new JsonStringEnumConverter(), new HCM.Application.Common.Models.UtcDateTimeConverter() }
    };

    public async Task RunAsync(Guid tenantId, Guid requestId, CancellationToken ct)
    {
        using var _ = tenant.BeginScope(tenantId);
        var r = await requests.GetRequiredAsync(requestId, ct);
        if (r.RequestStatus is DataSubjectRequestStatus.Completed or DataSubjectRequestStatus.Rejected) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(await CollectAsync(r.EmployeeId, ct), Json);
        var file = await files.SaveAsync($"personal-data-{clock.UtcNow:yyyyMMdd}.json", "application/json", bytes, "privacy", "Privacy", r.Id, false, ct);
        r.Complete(file.Id, clock.UtcNow);
        await uow.SaveChangesAsync(ct);
        if (await users.FindByEmployeeAsync(r.EmployeeId, ct) is { } u)
            await notifications.NotifyAsync(new NotificationRequest(tenantId, [u.UserId], "privacy.export.ready", new Dictionary<string, string>(), "/me/privacy"), ct);
    }

    internal async Task<object> CollectAsync(Guid employeeId, CancellationToken ct)
    {
        var e = await db.Query<Employee>().Include(x => x.Dependents).Include(x => x.Documents).Include(x => x.BankAccounts)
            .Include(x => x.Contracts).Include(x => x.JobHistory).Include(x => x.SalaryHistory).ThenInclude(s => s.Components)
            .FirstAsync(x => x.Id == employeeId, ct);
        var since = DateOnly.FromDateTime(clock.UtcNow).AddYears(-2);
        var leave = await db.Query<LeaveRequest>().Where(l => l.EmployeeId == employeeId)
            .Select(l => new { l.LeaveTypeId, l.StartDate, l.EndDate, l.Days, l.Reason, l.Status }).ToListAsync(ct);
        var attendance = await db.Query<AttendanceRecord>().Where(a => a.EmployeeId == employeeId && a.WorkDate >= since)
            .Select(a => new { a.WorkDate, a.FirstInUtc, a.LastOutUtc, a.WorkedMinutes, a.LateMinutes, a.Status }).ToListAsync(ct);
        var payslips = await (from p in db.Query<Payslip>()
                              join run in db.Query<PayrollRun>() on p.PayrollRunId equals run.Id
                              where p.EmployeeId == employeeId && (run.RunStatus == PayrollRunStatus.Published || run.RunStatus == PayrollRunStatus.Locked)
                              select new { run.Year, run.Month, p.Currency, p.GrossEarnings, p.TotalDeductions, p.NetPay }).ToListAsync(ct);
        var assets = await (from a in db.Query<AssetAssignment>() join s in db.Query<Asset>() on a.AssetId equals s.Id
                            where a.EmployeeId == employeeId select new { s.Tag, s.Name, a.AssignedOn, a.ReturnedOn }).ToListAsync(ct);
        var consents = e.UserId is { } uid
            ? await db.Query<ConsentRecord>().Where(c => c.UserId == uid).Select(c => new { c.Purpose, c.PolicyVersion, c.GrantedAt, c.WithdrawnAt }).ToListAsync(ct)
            : [];
        var logins = e.UserId is { } uid2
            ? await db.Query<LoginHistory>().Where(l => l.UserId == uid2).OrderByDescending(l => l.At).Take(500)
                .Select(l => new { l.At, l.IpAddress, l.UserAgent, l.Succeeded, l.Method }).ToListAsync(ct)
            : [];
        var account = e.UserId is { } uid3 ? await users.GetAsync(uid3, ct) : null;
        return new
        {
            generatedAt = clock.UtcNow,
            profile = new
            {
                e.EmployeeNumber, e.Name.FirstName, e.Name.MiddleName, e.Name.LastName, e.Name.NativeFullName, e.WorkEmail, e.PersonalEmail, e.MobilePhone, e.DateOfBirth,
                e.Gender, e.MaritalStatus, e.Nationality, e.Religion, e.HomeAddress, e.EmergencyContactName, e.EmergencyContactPhone, e.NationalIdNumber, e.TaxIdNumber,
                e.SocialSecurityNumber, e.HireDate, e.Status, e.JobTitle, e.CustomFieldsJson
            },
            account = account is null ? null : new { account.UserName, account.Email, account.Culture, account.PhoneNumber },
            dependents = e.Dependents.Select(d => new { d.Name, d.Relation, d.DateOfBirth, d.Gender, d.Nationality, d.IsInsured }),
            documents = e.Documents.Select(d => new { d.DocumentType, d.Number, d.IssuingCountry, d.IssueDate, d.ExpiryDate }),
            bankAccounts = e.BankAccounts.Select(b => new { b.BankName, b.AccountName, accountNumber = PayrollMapping.MaskAccount(encryptor.SafeDecrypt(b.AccountNumber)), b.Currency, b.IsPrimary }),
            contracts = e.Contracts.Select(c => new { c.ContractType, c.EffectiveFrom, c.EffectiveTo, c.NoticePeriodDays }),
            jobHistory = e.JobHistory.Select(j => new { j.EffectiveFrom, j.EffectiveTo, j.JobTitle, j.Reason }),
            salaryHistory = e.SalaryHistory.Select(s => new { s.EffectiveFrom, s.EffectiveTo, s.Currency, components = s.Components.Select(c => new { c.ComponentCode, c.Amount }) }),
            leave, attendance, payslips, assets, consents, logins
        };
    }
}

// ======================= Retention =======================

/// <summary>Nightly retention: purges old audit/login/notification rows and anonymises long-separated employees.</summary>
public sealed class DataRetentionJob(IReadStore db, ITenantContext tenant, IDataRetentionStore retention, ISettingsProvider<PrivacySettings> settings, EmployeeEraser eraser,
    IUnitOfWork uow, IClock clock, Microsoft.Extensions.Logging.ILogger<DataRetentionJob> logger)
{
    public async Task RunAllAsync(CancellationToken ct)
    {
        List<Guid> tenantIds;
        using (tenant.BeginScope(null)) tenantIds = await db.Query<Tenant>().Where(t => t.Status == TenantStatus.Active).Select(t => t.Id).ToListAsync(ct);
        foreach (var id in tenantIds)
        {
            try { await RunTenantAsync(id, ct); }
            catch (Exception ex) { logger.LogError(ex, "Retention failed for tenant {TenantId}", id); }
        }
    }

    public async Task RunTenantAsync(Guid tenantId, CancellationToken ct)
    {
        using var _ = tenant.BeginScope(tenantId);
        var s = await settings.GetAsync(null, ct);
        var now = clock.UtcNow;
        await retention.PurgeAuditLogsAsync(tenantId, now.AddDays(-s.AuditLogRetentionDays), ct);
        await retention.PurgeLoginHistoryAsync(tenantId, now.AddDays(-s.LoginHistoryRetentionDays), ct);
        await retention.PurgeNotificationsAsync(tenantId, now.AddDays(-180), ct);
        var cutoff = DateOnly.FromDateTime(now).AddYears(-s.TerminatedEmployeeRetentionYears);
        var due = await db.Query<Employee>().Where(e => e.Status == EmploymentStatus.Terminated && e.LastWorkingDate != null && e.LastWorkingDate < cutoff
                && !e.DisplayName.StartsWith("Former employee")).Select(e => e.Id).Take(200).ToListAsync(ct);
        foreach (var id in due)
        {
            try { await eraser.EraseAsync(id, ct); await uow.SaveChangesAsync(ct); }
            catch (DomainException ex) { logger.LogWarning("Skipped anonymising {EmployeeId}: {Reason}", id, ex.Message); }
        }
    }
}
