using System.Linq.Expressions;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Common;
using HCM.Domain.Assets;
using HCM.Domain.Attendance;
using HCM.Domain.Audit;
using HCM.Domain.Configuration;
using HCM.Domain.Dashboards;
using HCM.Domain.Employees;
using HCM.Domain.Files;
using HCM.Domain.Integration;
using HCM.Domain.Leave;
using HCM.Domain.Notifications;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Privacy;
using HCM.Domain.Reporting;
using HCM.Domain.Requests;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Domain.Workflow;
using HCM.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HCM.Infrastructure.Persistence;

/// <summary>
/// Single EF Core context for tenant data and identity. Every tenant-owned entity is filtered by the current tenant and soft-delete flag;
/// system-default rows (TenantOptionalEntity with null TenantId) are visible to every tenant.
/// </summary>
public sealed class HcmDbContext(DbContextOptions<HcmDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    /// <summary>Read by the global query filters at query time (EF parameterises context members).</summary>
    public Guid? CurrentTenantId => tenantContext.TenantId;

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<ApprovalDelegation> ApprovalDelegations => Set<ApprovalDelegation>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetAssignment> AssetAssignments => Set<AssetAssignment>();
    public DbSet<AssetCategory> AssetCategories => Set<AssetCategory>();
    public DbSet<AssetRequest> AssetRequests => Set<AssetRequest>();
    public DbSet<AttendancePunch> AttendancePunches => Set<AttendancePunch>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<BiometricDevice> BiometricDevices => Set<BiometricDevice>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<BusinessRuleDefinition> BusinessRuleDefinitions => Set<BusinessRuleDefinition>();
    public DbSet<ChecklistItem> ChecklistItems => Set<ChecklistItem>();
    public DbSet<ConsentRecord> ConsentRecords => Set<ConsentRecord>();
    public DbSet<CostCenter> CostCenters => Set<CostCenter>();
    public DbSet<Dimension> Dimensions => Set<Dimension>();
    public DbSet<DimensionValue> DimensionValues => Set<DimensionValue>();
    public DbSet<Region> Regions => Set<Region>();
    public DbSet<CostAllocation> CostAllocations => Set<CostAllocation>();
    public DbSet<GlAccountMapping> GlAccountMappings => Set<GlAccountMapping>();
    public DbSet<StatutoryRuleSet> StatutoryRuleSets => Set<StatutoryRuleSet>();
    public DbSet<GratuityRule> GratuityRules => Set<GratuityRule>();
    public DbSet<InterCompanyTransfer> InterCompanyTransfers => Set<InterCompanyTransfer>();
    public DbSet<GratuityOpening> GratuityOpenings => Set<GratuityOpening>();
    public DbSet<ProvisionEntry> ProvisionEntries => Set<ProvisionEntry>();
    public DbSet<EmployeeDimensionValue> EmployeeDimensionValues => Set<EmployeeDimensionValue>();
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<CustomFieldDefinition> CustomFieldDefinitions => Set<CustomFieldDefinition>();
    public DbSet<Dashboard> Dashboards => Set<Dashboard>();
    public DbSet<DashboardWidget> DashboardWidgets => Set<DashboardWidget>();
    public DbSet<DataSubjectRequest> DataSubjectRequests => Set<DataSubjectRequest>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Dependent> Dependents => Set<Dependent>();
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeeChangeRequest> EmployeeChangeRequests => Set<EmployeeChangeRequest>();
    public DbSet<EmployeeDocument> EmployeeDocuments => Set<EmployeeDocument>();
    public DbSet<EmploymentContract> EmploymentContracts => Set<EmploymentContract>();
    public DbSet<SecondaryAssignment> SecondaryAssignments => Set<SecondaryAssignment>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<ExportJob> ExportJobs => Set<ExportJob>();
    public DbSet<FormLayout> FormLayouts => Set<FormLayout>();
    public DbSet<Grade> Grades => Set<Grade>();
    public DbSet<GroupPermission> GroupPermissions => Set<GroupPermission>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<HolidayCalendar> HolidayCalendars => Set<HolidayCalendar>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<JobAssignment> JobAssignments => Set<JobAssignment>();
    public DbSet<LeaveLedgerEntry> LeaveLedgerEntries => Set<LeaveLedgerEntry>();
    public DbSet<LeavePolicy> LeavePolicies => Set<LeavePolicy>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LegalEntity> LegalEntities => Set<LegalEntity>();
    public DbSet<LetterRequest> LetterRequests => Set<LetterRequest>();
    public DbSet<ListView> ListViews => Set<ListView>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanRepayment> LoanRepayments => Set<LoanRepayment>();
    public DbSet<EmployeeTaxProfile> EmployeeTaxProfiles => Set<EmployeeTaxProfile>();
    public DbSet<TenantUpgrade> TenantUpgrades => Set<TenantUpgrade>();
    public DbSet<LoginHistory> LoginHistory => Set<LoginHistory>();
    public DbSet<LookupType> LookupTypes => Set<LookupType>();
    public DbSet<LookupValue> LookupValues => Set<LookupValue>();
    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<OvertimeRule> OvertimeRules => Set<OvertimeRule>();
    public DbSet<PayComponent> PayComponents => Set<PayComponent>();
    public DbSet<PayrollAdjustment> PayrollAdjustments => Set<PayrollAdjustment>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayslipLine> PayslipLines => Set<PayslipLine>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<PlanPrice> PlanPrices => Set<PlanPrice>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<RegularizationRequest> RegularizationRequests => Set<RegularizationRequest>();
    public DbSet<ReportDefinition> ReportDefinitions => Set<ReportDefinition>();
    public DbSet<ReportSubscription> ReportSubscriptions => Set<ReportSubscription>();
    public DbSet<RequestType> RequestTypes => Set<RequestType>();
    public DbSet<SalaryComponentAmount> SalaryComponentAmounts => Set<SalaryComponentAmount>();
    public DbSet<SalaryRecord> SalaryRecords => Set<SalaryRecord>();
    public DbSet<SalaryStructure> SalaryStructures => Set<SalaryStructure>();
    public DbSet<SalaryStructureLine> SalaryStructureLines => Set<SalaryStructureLine>();
    public DbSet<ServiceRequest> ServiceRequests => Set<ServiceRequest>();
    public DbSet<SettingDefinition> SettingDefinitions => Set<SettingDefinition>();
    public DbSet<SettingValue> SettingValues => Set<SettingValue>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<ShiftAssignment> ShiftAssignments => Set<ShiftAssignment>();
    public DbSet<RosterDay> RosterDays => Set<RosterDay>();
    public DbSet<RosterPattern> RosterPatterns => Set<RosterPattern>();
    public DbSet<DutyPost> DutyPosts => Set<DutyPost>();
    public DbSet<StaffingRule> StaffingRules => Set<StaffingRule>();
    public DbSet<ShiftSwap> ShiftSwaps => Set<ShiftSwap>();
    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Timesheet> Timesheets => Set<Timesheet>();
    public DbSet<TimesheetEntry> TimesheetEntries => Set<TimesheetEntry>();
    public DbSet<TranslationOverride> TranslationOverrides => Set<TranslationOverride>();
    public DbSet<UserGroup> UserGroups => Set<UserGroup>();
    public DbSet<UserGroupMember> UserGroupMembers => Set<UserGroupMember>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();
    public DbSet<WorkflowDefinition> WorkflowDefinitions => Set<WorkflowDefinition>();
    public DbSet<WorkflowHistoryEntry> WorkflowHistoryEntries => Set<WorkflowHistoryEntry>();
    public DbSet<WorkflowInstance> WorkflowInstances => Set<WorkflowInstance>();
    public DbSet<WorkflowStepDefinition> WorkflowStepDefinitions => Set<WorkflowStepDefinition>();
    public DbSet<WorkflowTask> WorkflowTasks => Set<WorkflowTask>();

    /// <summary>True when running on PostgreSQL (Npgsql); SQL Server otherwise.</summary>
    public bool IsPostgreSql => Database.IsNpgsql();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        ValueConventions.Apply(b, IsPostgreSql);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        IdentityModel.Configure(b);
        b.ApplyConfigurationsFromAssembly(typeof(HcmDbContext).Assembly);

        foreach (var et in b.Model.GetEntityTypes().Where(t => t.BaseType is null && typeof(Entity).IsAssignableFrom(t.ClrType)).ToList())
        {
            var clr = et.ClrType;
            // SQL Server maintains rowversion itself; on PostgreSQL the unit of work issues a new version on every insert and update.
            if (IsPostgreSql) b.Entity(clr).Property(nameof(Entity.RowVersion)).IsConcurrencyToken().ValueGeneratedNever();
            else b.Entity(clr).Property(nameof(Entity.RowVersion)).IsRowVersion();
            // Keys are generated client-side (Guid v7); without this, new children reached through a tracked parent's navigation are treated as existing rows.
            b.Entity(clr).Property(nameof(Entity.Id)).ValueGeneratedNever();
            b.Entity(clr).Ignore(nameof(Entity.DomainEvents));
            if (typeof(ITenantScoped).IsAssignableFrom(clr)) b.Entity(clr).HasIndex(nameof(ITenantScoped.TenantId));
            b.Entity(clr).HasQueryFilter(BuildFilter(clr));
        }
        if (IsPostgreSql) PostgreSqlModel.Apply(b);
    }

    private LambdaExpression BuildFilter(Type clr)
    {
        var e = Expression.Parameter(clr, "e");
        Expression notDeleted = Expression.Not(Expression.Property(e, nameof(Entity.IsDeleted)));
        Expression<Func<Guid?>> current = () => CurrentTenantId;
        Expression? tenant = null;
        if (typeof(ITenantScoped).IsAssignableFrom(clr))
            tenant = Expression.Equal(Expression.Convert(Expression.Property(e, nameof(ITenantScoped.TenantId)), typeof(Guid?)), current.Body);
        else if (typeof(ITenantOptional).IsAssignableFrom(clr))
        {
            var tid = Expression.Property(e, nameof(ITenantOptional.TenantId));
            tenant = Expression.OrElse(Expression.Equal(tid, Expression.Constant(null, typeof(Guid?))), Expression.Equal(tid, current.Body));
        }
        else if (clr == typeof(AuditLog) || clr == typeof(LoginHistory))
            tenant = Expression.Equal(Expression.Property(e, "TenantId"), current.Body);
        var body = tenant is null ? notDeleted : Expression.AndAlso(notDeleted, tenant);
        return Expression.Lambda(body, e);
    }
}
