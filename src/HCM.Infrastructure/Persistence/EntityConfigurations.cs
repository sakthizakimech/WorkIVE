using HCM.Domain.Assets;
using HCM.Domain.Attendance;
using HCM.Domain.Audit;
using HCM.Domain.Configuration;
using HCM.Domain.Dashboards;
using HCM.Domain.Employees;
using HCM.Domain.Files;
using HCM.Domain.Integration;
using HCM.Domain.Leave;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Reporting;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HCM.Infrastructure.Persistence;

// Explicit configuration only where conventions are not enough: complex types, unique keys and lengths of indexed strings.

internal sealed class EmployeeConfig : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> b)
    {
        b.ComplexProperty(e => e.Name, n =>
        {
            n.Property(x => x.FirstName).HasColumnName("FirstName").HasMaxLength(100).IsRequired();
            n.Property(x => x.MiddleName).HasColumnName("MiddleName").HasMaxLength(100);
            n.Property(x => x.LastName).HasColumnName("LastName").HasMaxLength(100).IsRequired();
            n.Property(x => x.NativeFullName).HasColumnName("NativeFullName").HasMaxLength(300);
        });
        b.Property(e => e.EmployeeNumber).HasMaxLength(50);
        b.Property(e => e.DisplayName).HasMaxLength(300);
        b.Property(e => e.WorkEmail).HasMaxLength(256);
        b.Property(e => e.CountryCode).HasMaxLength(2);
        b.Property(e => e.JobTitle).HasMaxLength(200);
        b.HasIndex(e => new { e.TenantId, e.EmployeeNumber }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(e => new { e.TenantId, e.WorkEmail });
        b.HasIndex(e => new { e.TenantId, e.ManagerId });
        b.HasIndex(e => new { e.TenantId, e.DepartmentId, e.Status });
        b.HasMany(e => e.Dependents).WithOne().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Documents).WithOne().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.BankAccounts).WithOne().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Dimensions).WithOne().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.SecondaryAssignments).WithOne().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(e => new { e.TenantId, e.FunctionalManagerId });
        b.Ignore(e => e.StatutoryProfile);
    }
}

internal sealed class SecondaryAssignmentConfig : IEntityTypeConfiguration<SecondaryAssignment>
{
    public void Configure(EntityTypeBuilder<SecondaryAssignment> b)
    {
        b.Property(x => x.JobTitle).HasMaxLength(200);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.Fte).HasPrecision(6, 4);
        b.Property(x => x.RechargePercent).HasPrecision(5, 2);
        b.HasIndex(x => new { x.TenantId, x.LegalEntityId });
        b.HasIndex(x => new { x.TenantId, x.ManagerId });
    }
}

internal sealed class EmployeeDimensionValueConfig : IEntityTypeConfiguration<EmployeeDimensionValue>
{
    public void Configure(EntityTypeBuilder<EmployeeDimensionValue> b)
    {
        b.HasIndex(x => new { x.TenantId, x.DimensionId, x.DimensionValueId });
        b.HasIndex(x => new { x.EmployeeId, x.DimensionId }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class DimensionConfig : IEntityTypeConfiguration<Dimension>
{
    public void Configure(EntityTypeBuilder<Dimension> b)
    {
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Description).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class DimensionValueConfig : IEntityTypeConfiguration<DimensionValue>
{
    public void Configure(EntityTypeBuilder<DimensionValue> b)
    {
        b.Property(x => x.Code).HasMaxLength(50);
        b.Property(x => x.ExternalCode).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.DimensionId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class RegionConfig : IEntityTypeConfiguration<Region>
{
    public void Configure(EntityTypeBuilder<Region> b)
    {
        b.Property(x => x.Code).HasMaxLength(30);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class TenantUpgradeConfig : IEntityTypeConfiguration<TenantUpgrade>
{
    public void Configure(EntityTypeBuilder<TenantUpgrade> b)
    {
        b.Property(u => u.Key).HasMaxLength(100);
        b.HasIndex(u => new { u.TenantId, u.Key }).IsUnique();
    }
}

internal sealed class EmployeeTaxProfileConfig : IEntityTypeConfiguration<EmployeeTaxProfile>
{
    public void Configure(EntityTypeBuilder<EmployeeTaxProfile> b)
    {
        b.HasIndex(p => new { p.TenantId, p.EmployeeId, p.TaxYear }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(p => new { p.TenantId, p.TaxYear, p.DeclarationStatus });
        b.Property(p => p.UkTaxCode).HasMaxLength(16);
        b.Property(p => p.UkStudentLoanPlans).HasMaxLength(32);
        b.Property(p => p.ReviewNote).HasMaxLength(1000);
        b.Property(p => p.IndiaDeclarationsJson).HasMaxLength(4000);
    }
}

internal sealed class TenantConfig : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.Property(t => t.Subdomain).HasMaxLength(63);
        b.Property(t => t.Name).HasMaxLength(200);
        b.HasIndex(t => t.Subdomain).IsUnique();
    }
}

internal sealed class PlanConfig : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> b)
    {
        b.Property(p => p.Code).HasMaxLength(50);
        b.HasIndex(p => p.Code).IsUnique();
    }
}

internal sealed class InvoiceConfig : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        b.Property(i => i.Number).HasMaxLength(30);
        b.Property(i => i.PaymentOrderId).HasMaxLength(64);
        b.HasIndex(i => i.Number).IsUnique();
    }
}

internal sealed class NumberSequenceConfig : IEntityTypeConfiguration<NumberSequence>
{
    public void Configure(EntityTypeBuilder<NumberSequence> b)
    {
        b.Property(x => x.Code).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class ApiKeyConfig : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> b)
    {
        b.Property(x => x.Prefix).HasMaxLength(20);
        b.Property(x => x.KeyHash).HasMaxLength(100);
        b.HasIndex(x => x.Prefix).IsUnique();
    }
}

internal sealed class StoredFileConfig : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> b)
    {
        b.Property(x => x.OwnerEntityType).HasMaxLength(50);
        b.Property(x => x.StorageKey).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.OwnerEntityType, x.OwnerEntityId });
    }
}

internal sealed class SettingValueConfig : IEntityTypeConfiguration<SettingValue>
{
    public void Configure(EntityTypeBuilder<SettingValue> b)
    {
        b.Property(x => x.Key).HasMaxLength(100);
        b.Property(x => x.ScopeValue).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Key, x.EffectiveFrom });
    }
}

internal sealed class SettingDefinitionConfig : IEntityTypeConfiguration<SettingDefinition>
{
    public void Configure(EntityTypeBuilder<SettingDefinition> b)
    {
        b.Property(x => x.Key).HasMaxLength(100);
        b.HasIndex(x => x.Key).IsUnique();
    }
}

internal sealed class MenuItemConfig : IEntityTypeConfiguration<MenuItem>
{
    public void Configure(EntityTypeBuilder<MenuItem> b)
    {
        b.Property(x => x.Key).HasMaxLength(100);
        b.Property(x => x.ParentKey).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Key });
    }
}

internal sealed class LookupTypeConfig : IEntityTypeConfiguration<LookupType>
{
    public void Configure(EntityTypeBuilder<LookupType> b)
    {
        b.Property(x => x.Code).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.Code });
    }
}

internal sealed class ReportDefinitionConfig : IEntityTypeConfiguration<ReportDefinition>
{
    public void Configure(EntityTypeBuilder<ReportDefinition> b)
    {
        b.Property(x => x.Code).HasMaxLength(100);
        b.Property(x => x.DatasetCode).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.Code });
    }
}

internal sealed class DashboardConfig : IEntityTypeConfiguration<Dashboard>
{
    public void Configure(EntityTypeBuilder<Dashboard> b)
    {
        b.Property(x => x.Code).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Code, x.OwnerUserId });
    }
}

internal sealed class PayrollRunConfig : IEntityTypeConfiguration<PayrollRun>
{
    public void Configure(EntityTypeBuilder<PayrollRun> b)
    {
        b.Property(x => x.Currency).HasMaxLength(3);
        b.HasIndex(x => new { x.TenantId, x.LegalEntityId, x.Year, x.Month });
    }
}

internal sealed class PayslipConfig : IEntityTypeConfiguration<Payslip>
{
    public void Configure(EntityTypeBuilder<Payslip> b)
    {
        b.Property(x => x.EmployeeNumber).HasMaxLength(50);
        b.Property(x => x.EmployeeName).HasMaxLength(300);
        b.Property(x => x.Currency).HasMaxLength(3);
        b.HasIndex(x => new { x.TenantId, x.EmployeeId });
        b.HasIndex(x => x.PayrollRunId);
    }
}

internal sealed class PayComponentConfig : IEntityTypeConfiguration<PayComponent>
{
    public void Configure(EntityTypeBuilder<PayComponent> b)
    {
        b.Property(x => x.Code).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.Code, x.CountryCode });
        b.Property(x => x.CountryCode).HasMaxLength(2);
    }
}

internal sealed class LeaveLedgerConfig : IEntityTypeConfiguration<LeaveLedgerEntry>
{
    public void Configure(EntityTypeBuilder<LeaveLedgerEntry> b)
    {
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.LeaveTypeId, x.Year });
        b.HasIndex(x => new { x.TenantId, x.ReferenceId });
    }
}

internal sealed class LeaveTypeConfig : IEntityTypeConfiguration<LeaveType>
{
    public void Configure(EntityTypeBuilder<LeaveType> b) => b.Property(x => x.Code).HasMaxLength(50);
}

internal sealed class LeaveRequestConfig : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> b) => b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.StartDate });
}

internal sealed class AttendanceRecordConfig : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> b) =>
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.WorkDate }).IsUnique().HasFilter("[IsDeleted] = 0");
}

internal sealed class RosterDayConfig : IEntityTypeConfiguration<RosterDay>
{
    public void Configure(EntityTypeBuilder<RosterDay> b)
    {
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Ignore(x => x.Published);
        b.Ignore(x => x.Planned);
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.Date }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => new { x.TenantId, x.Date });
    }
}

internal sealed class RosterPatternConfig : IEntityTypeConfiguration<RosterPattern>
{
    public void Configure(EntityTypeBuilder<RosterPattern> b)
    {
        b.Property(x => x.Code).HasMaxLength(20);
        b.Property(x => x.Name).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class DutyPostConfig : IEntityTypeConfiguration<DutyPost>
{
    public void Configure(EntityTypeBuilder<DutyPost> b)
    {
        b.Property(x => x.Code).HasMaxLength(20);
        b.Property(x => x.Name).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasFilter("[IsDeleted] = 0");
    }
}

internal sealed class StaffingRuleConfig : IEntityTypeConfiguration<StaffingRule>
{
    public void Configure(EntityTypeBuilder<StaffingRule> b) => b.Property(x => x.Name).HasMaxLength(200);
}

internal sealed class ShiftSwapConfig : IEntityTypeConfiguration<ShiftSwap>
{
    public void Configure(EntityTypeBuilder<ShiftSwap> b)
    {
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.DecisionNote).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.RequesterId, x.Date });
        b.HasIndex(x => new { x.TenantId, x.Status });
    }
}

internal sealed class AttendancePunchConfig : IEntityTypeConfiguration<AttendancePunch>
{
    public void Configure(EntityTypeBuilder<AttendancePunch> b)
    {
        b.Property(x => x.ClientId).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.ClientId });
    }
}

internal sealed class AssetConfig : IEntityTypeConfiguration<Asset>
{
    public void Configure(EntityTypeBuilder<Asset> b)
    {
        b.Property(x => x.Tag).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.Tag }).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => new { x.TenantId, x.CurrentEmployeeId });
    }
}

internal sealed class WorkflowTaskConfig : IEntityTypeConfiguration<WorkflowTask>
{
    public void Configure(EntityTypeBuilder<WorkflowTask> b) => b.HasIndex(x => new { x.TenantId, x.AssigneeUserId, x.Status });
}

internal sealed class WorkflowInstanceConfig : IEntityTypeConfiguration<WorkflowInstance>
{
    public void Configure(EntityTypeBuilder<WorkflowInstance> b)
    {
        b.Ignore(x => x.PendingTasks);
        b.Property(x => x.SubjectType).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.SubjectType, x.SubjectId });
        b.HasIndex(x => new { x.TenantId, x.InitiatorUserId, x.Status });
    }
}

internal sealed class NotificationConfig : IEntityTypeConfiguration<HCM.Domain.Notifications.Notification>
{
    public void Configure(EntityTypeBuilder<HCM.Domain.Notifications.Notification> b) => b.HasIndex(x => new { x.TenantId, x.UserId, x.IsRead });
}

internal sealed class TranslationOverrideConfig : IEntityTypeConfiguration<TranslationOverride>
{
    public void Configure(EntityTypeBuilder<TranslationOverride> b)
    {
        b.Property(x => x.Language).HasMaxLength(10);
        b.Property(x => x.Key).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Language, x.Key });
    }
}

internal sealed class AuditLogConfig : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.Property(x => x.EntityId).HasMaxLength(64);
        b.HasIndex(x => new { x.TenantId, x.EntityType, x.EntityId });
        b.HasIndex(x => new { x.TenantId, x.At });
    }
}

internal sealed class LoginHistoryConfig : IEntityTypeConfiguration<LoginHistory>
{
    public void Configure(EntityTypeBuilder<LoginHistory> b)
    {
        b.ToTable("LoginHistory");
        b.HasIndex(x => new { x.TenantId, x.UserId, x.At });
    }
}

internal sealed class OutboxConfig : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> b)
    {
        b.Property(x => x.Type).HasMaxLength(300);
        b.HasIndex(x => new { x.ProcessedOn, x.OccurredOn });
    }
}

internal sealed class IdempotencyConfig : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.Property(x => x.Key).HasMaxLength(200);
        b.HasIndex(x => new { x.TenantId, x.Key }).IsUnique();
    }
}

internal sealed class CountryConfig : IEntityTypeConfiguration<Country>
{
    public void Configure(EntityTypeBuilder<Country> b)
    {
        b.Property(x => x.Code).HasMaxLength(2);
        b.HasIndex(x => x.Code).IsUnique();
    }
}

internal sealed class ExchangeRateConfig : IEntityTypeConfiguration<ExchangeRate>
{
    public void Configure(EntityTypeBuilder<ExchangeRate> b)
    {
        b.Property(x => x.FromCurrency).HasMaxLength(3);
        b.Property(x => x.ToCurrency).HasMaxLength(3);
        b.HasIndex(x => new { x.FromCurrency, x.ToCurrency, x.EffectiveDate });
    }
}

internal sealed class UserGroupConfig : IEntityTypeConfiguration<UserGroup>
{
    public void Configure(EntityTypeBuilder<UserGroup> b)
    {
        b.Property(x => x.Code).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.Code });
    }
}

internal sealed class UserGroupMemberConfig : IEntityTypeConfiguration<UserGroupMember>
{
    public void Configure(EntityTypeBuilder<UserGroupMember> b) => b.HasIndex(x => new { x.TenantId, x.UserId });
}

internal sealed class CostAllocationConfig : IEntityTypeConfiguration<CostAllocation>
{
    public void Configure(EntityTypeBuilder<CostAllocation> b)
    {
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.EffectiveFrom });
        b.Property(x => x.Note).HasMaxLength(500);
    }
}

internal sealed class StatutoryRuleSetConfig : IEntityTypeConfiguration<StatutoryRuleSet>
{
    public void Configure(EntityTypeBuilder<StatutoryRuleSet> b)
    {
        b.Property(x => x.CountryCode).HasMaxLength(2);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.CountryCode, x.LegalEntityId, x.EffectiveFrom }).IsUnique();
    }
}

internal sealed class InterCompanyTransferConfig : IEntityTypeConfiguration<InterCompanyTransfer>
{
    public void Configure(EntityTypeBuilder<InterCompanyTransfer> b)
    {
        b.Property(x => x.PreviousEmployeeNumber).HasMaxLength(30);
        b.Property(x => x.NewEmployeeNumber).HasMaxLength(30);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.SettledGratuity).HasPrecision(18, 2);
        b.Property(x => x.EncashedLeaveAmount).HasPrecision(18, 2);
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.EffectiveDate });
    }
}

internal sealed class GratuityRuleConfig : IEntityTypeConfiguration<GratuityRule>
{
    public void Configure(EntityTypeBuilder<GratuityRule> b)
    {
        b.Property(x => x.Code).HasMaxLength(30);
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.CountryCode).HasMaxLength(2);
        b.Property(x => x.MinServiceYears).HasPrecision(9, 4);
        b.Property(x => x.CapMonths).HasPrecision(9, 4);
        b.HasIndex(x => new { x.TenantId, x.CountryCode, x.LegalEntityId, x.EffectiveFrom });
    }
}

internal sealed class GratuityOpeningConfig : IEntityTypeConfiguration<GratuityOpening>
{
    public void Configure(EntityTypeBuilder<GratuityOpening> b)
    {
        b.Property(x => x.AccruedAmount).HasPrecision(18, 2);
        b.Property(x => x.AlreadyPaid).HasPrecision(18, 2);
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.EmployeeId }).IsUnique();
    }
}

internal sealed class ProvisionEntryConfig : IEntityTypeConfiguration<ProvisionEntry>
{
    public void Configure(EntityTypeBuilder<ProvisionEntry> b)
    {
        b.Property(x => x.Closing).HasPrecision(18, 2);
        b.Property(x => x.Movement).HasPrecision(18, 2);
        b.Property(x => x.Currency).HasMaxLength(3);
        b.Property(x => x.Basis).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.LegalEntityId, x.Year, x.Month });
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.Kind, x.Year, x.Month });
    }
}

internal sealed class GlAccountMappingConfig : IEntityTypeConfiguration<GlAccountMapping>
{
    public void Configure(EntityTypeBuilder<GlAccountMapping> b)
    {
        b.Property(x => x.ComponentCode).HasMaxLength(50);
        b.Property(x => x.Account).HasMaxLength(50);
        b.HasIndex(x => new { x.TenantId, x.LegalEntityId, x.ComponentCode, x.Kind });
    }
}
