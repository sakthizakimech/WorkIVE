using Dapper;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Assets;
using HCM.Domain.Attendance;
using HCM.Domain.Audit;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Notifications;
using HCM.Domain.Payroll;
using HCM.Domain.Requests;
using HCM.Domain.Security;
using HCM.Domain.Workflow;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace HCM.Infrastructure.Persistence;

/// <summary>Dapper reads for the report engine; uses the "Reporting" connection (read replica) when configured.</summary>
public sealed class ReportingConnection(IConfiguration configuration, ITenantContext tenant, DatabaseOptions database) : IReportingConnection
{
    private readonly DatabaseProvider provider = database.Provider;

    public SqlDialect Dialect => provider == DatabaseProvider.PostgreSql ? SqlDialect.PostgreSql : SqlDialect.SqlServer;

    private string ConnectionString => DatabaseProviders.NormalizeConnectionString(
        tenant.ConnectionString ?? configuration.GetConnectionString("Reporting") ?? configuration.GetConnectionString("Default")
        ?? throw new InvalidOperationException("Connection string 'Default' is not configured."), provider);

    private DbConnection Open() => provider == DatabaseProvider.PostgreSql ? new NpgsqlConnection(ConnectionString) : new SqlConnection(ConnectionString);

    public async Task<IReadOnlyList<IDictionary<string, object?>>> QueryAsync(string sql, object? parameters, CancellationToken ct)
    {
        await using var conn = Open();
        var rows = await conn.QueryAsync(new CommandDefinition(sql, parameters, commandTimeout: 120, cancellationToken: ct));
        return rows.Select(r => (IDictionary<string, object?>)new Dictionary<string, object?>((IDictionary<string, object?>)r, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    public async Task<T?> ScalarAsync<T>(string sql, object? parameters, CancellationToken ct)
    {
        await using var conn = Open();
        return await conn.ExecuteScalarAsync<T>(new CommandDefinition(sql, parameters, commandTimeout: 120, cancellationToken: ct));
    }
}

public sealed class DataRetentionStore(HcmDbContext db) : IDataRetentionStore
{
    public Task<int> PurgeAuditLogsAsync(Guid tenantId, DateTime before, CancellationToken ct) =>
        db.Set<AuditLog>().IgnoreQueryFilters().Where(a => a.TenantId == tenantId && a.At < before).ExecuteDeleteAsync(ct);

    public Task<int> PurgeLoginHistoryAsync(Guid tenantId, DateTime before, CancellationToken ct) =>
        db.Set<LoginHistory>().IgnoreQueryFilters().Where(a => a.TenantId == tenantId && a.At < before).ExecuteDeleteAsync(ct);

    public Task<int> PurgeNotificationsAsync(Guid tenantId, DateTime before, CancellationToken ct) =>
        db.Set<Notification>().IgnoreQueryFilters().Where(n => n.TenantId == tenantId && n.CreatedAt < before && n.IsRead).ExecuteDeleteAsync(ct);

    public Task<int> ScrubAuditForEntityAsync(Guid tenantId, string entityType, string entityId, CancellationToken ct) =>
        db.Set<AuditLog>().IgnoreQueryFilters().Where(a => a.TenantId == tenantId && a.EntityType == entityType && a.EntityId == entityId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.OldValuesJson, (string?)null).SetProperty(a => a.NewValuesJson, (string?)"{\"anonymised\":true}"), ct);
}

/// <summary>Gap-free document numbers: the sequence row is locked (UPDLOCK on SQL Server, FOR UPDATE on PostgreSQL) for the rest of the transaction.</summary>
public sealed class NumberSequenceService(HcmDbContext db, ITenantContext tenant, IClock clock, IUnitOfWork uow) : INumberSequenceService
{
    public async Task<string> NextAsync(string code, CancellationToken ct, string? legalEntityCode = null)
    {
        var tenantId = tenant.RequireTenantId();
        var key = code.ToUpperInvariant();
        var seq = db.ChangeTracker.Entries<NumberSequence>().Select(e => e.Entity).FirstOrDefault(s => s.Code == key && s.TenantId == tenantId);
        if (seq is null && db.IsPostgreSql)
            seq = await db.Set<NumberSequence>()
                .FromSqlInterpolated($"SELECT * FROM numbersequences WHERE tenantid = {tenantId} AND code = {key} AND isdeleted = false FOR UPDATE")
                .FirstOrDefaultAsync(ct);
        else if (seq is null)
            seq = await db.Set<NumberSequence>()
                .FromSqlInterpolated($"SELECT * FROM NumberSequences WITH (UPDLOCK, ROWLOCK) WHERE TenantId = {tenantId} AND Code = {key} AND IsDeleted = 0")
                .FirstOrDefaultAsync(ct);
        seq ??= await db.Set<NumberSequence>().FirstOrDefaultAsync(s => s.Code == key, ct);
        if (seq is null)
        {
            var prefix = (key.Length > 3 ? key[..3] : key) + "-";
            seq = NumberSequence.Create(tenantId, key, prefix, "{PREFIX}{SEQ:5}", SequenceReset.Never);
            db.Set<NumberSequence>().Add(seq);
        }
        var value = seq.Next(clock.UtcNow, legalEntityCode);
        if (!uow.HasActiveTransaction) await db.SaveChangesAsync(ct);
        return value;
    }
}

/// <summary>Resolves the aggregate behind a workflow instance so the engine can apply approve/reject transitions.</summary>
public sealed class WorkflowSubjectStore(HcmDbContext db) : IWorkflowSubjectStore
{
    public async Task<IWorkflowSubject> LoadAsync(string subjectType, Guid subjectId, CancellationToken ct)
    {
        IWorkflowSubject? subject = subjectType switch
        {
            WorkflowSubjectTypes.LeaveRequest => await db.Set<LeaveRequest>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            WorkflowSubjectTypes.AttendanceRegularization => await db.Set<RegularizationRequest>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            WorkflowSubjectTypes.PayrollRun => await db.Set<PayrollRun>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            WorkflowSubjectTypes.EmployeeChange => await db.Set<EmployeeChangeRequest>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            WorkflowSubjectTypes.AssetRequest => await db.Set<AssetRequest>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            WorkflowSubjectTypes.LetterRequest => await db.Set<LetterRequest>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            WorkflowSubjectTypes.ServiceRequest => await db.Set<ServiceRequest>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            WorkflowSubjectTypes.Loan => await db.Set<Loan>().FirstOrDefaultAsync(x => x.Id == subjectId, ct),
            _ => throw new NotSupportedException($"Workflow subject type '{subjectType}' is not supported.")
        };
        return subject ?? throw new NotFoundException(subjectType, subjectId);
    }
}
