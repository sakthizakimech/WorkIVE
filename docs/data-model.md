# Data model

One database for all tenants, on SQL Server or PostgreSQL. There are 106 tables, created by the EF Core migration `InitialCreate`. Each provider has its own migrations: SQL Server in `src/HCM.Infrastructure/Persistence/Migrations`, PostgreSQL in the `src/HCM.Migrations.PostgreSql` project. On PostgreSQL, names are lower-case and text columns use `citext`.

Conventions on every table:

| Column | Meaning |
|---|---|
| `Id` | `uniqueidentifier`, a time-ordered GUID v7 generated in the application |
| `TenantId` | Owning tenant. Indexed; enforced by a global query filter. Nullable on reference data that has platform defaults (menus, reports, templates, lookups). |
| `CreatedAt/By`, `UpdatedAt/By` | Stamped by the unit of work |
| `IsDeleted` | Soft delete, hidden by the global query filter |
| `RowVersion` | Optimistic concurrency token |

Localised names are stored as JSON (`{"en": "...", "ar": "..."}`). Sensitive values are stored encrypted (see [architecture](architecture.md#security)).

Solid lines below are real foreign keys, which exist only inside an aggregate. Dotted lines are references by ID between aggregates. Tenancy and audit columns are left out.

## Organization and employees

```mermaid
erDiagram
  Tenants ||..o{ LegalEntities : owns
  LegalEntities ||..o{ Branches : has
  LegalEntities ||..o{ CostCenters : has
  LegalEntities ||..o{ Departments : has
  Departments ||..o{ Departments : "parent of"
  Departments ||..o{ Teams : has
  Departments ||..o{ Positions : has
  Grades ||..o{ Positions : "graded"
  Branches }o..|| HolidayCalendars : uses
  HolidayCalendars ||--o{ Holidays : contains

  Employees }o..|| LegalEntities : "employed by"
  Employees }o..o| Branches : "based at"
  Employees }o..o| Departments : "works in"
  Employees }o..o| Teams : "member of"
  Employees }o..o| Positions : holds
  Employees }o..o| Employees : "reports to (ManagerId)"
  Employees ||--o{ JobAssignments : "history"
  Employees ||--o{ EmploymentContracts : has
  Employees ||--o{ SalaryRecords : "salary history"
  SalaryRecords ||--o{ SalaryComponentAmounts : "split into"
  SalaryRecords }o..o| SalaryStructures : "based on"
  Employees ||--o{ BankAccounts : has
  Employees ||--o{ Dependents : has
  Employees ||--o{ EmployeeDocuments : has
  Employees ||--o{ ChecklistItems : "on/offboarding"
  Employees ||..o{ EmployeeChangeRequests : "self-service edits"
  Users }o..o| Employees : "login of"
```

## Leave and attendance

```mermaid
erDiagram
  LeaveTypes ||..o{ LeavePolicies : "rules per entity / grade"
  Employees ||..o{ LeaveRequests : submits
  LeaveTypes ||..o{ LeaveRequests : "of type"
  Employees ||..o{ LeaveLedgerEntries : "balance movements"
  LeaveTypes ||..o{ LeaveLedgerEntries : "per type"
  LeaveRequests ||..o| WorkflowInstances : "approved via"

  OvertimeRules ||..o{ Shifts : "applies to"
  Shifts ||..o{ ShiftAssignments : roster
  Employees ||..o{ ShiftAssignments : rostered
  Employees ||..o{ RosterDays : "planned per date"
  Shifts ||..o{ RosterDays : works
  DutyPosts ||..o{ RosterDays : at
  Employees ||..o{ ShiftSwaps : requests
  Employees ||..o{ AttendanceRecords : "one per day"
  AttendanceRecords ||--o{ AttendancePunches : "in/out punches"
  BiometricDevices ||..o{ AttendancePunches : "captured by"
  Employees ||..o{ RegularizationRequests : "corrections"
  Employees ||..o{ Timesheets : "per period"
  Timesheets ||--o{ TimesheetEntries : contains
```

The leave balance is never stored as a single number. It is the sum of `LeaveLedgerEntries`: accrual, carry-forward, adjustment, taken, encashed and expired.

## Payroll

```mermaid
erDiagram
  PayComponents ||..o{ SalaryStructureLines : "used in"
  SalaryStructures ||--o{ SalaryStructureLines : has
  LegalEntities ||..o{ PayrollRuns : "runs for"
  PayrollRuns ||--o{ Payslips : produces
  Payslips ||--o{ PayslipLines : "earnings / deductions"
  Employees ||..o{ Payslips : receives
  Employees ||..o{ PayrollAdjustments : "one-off items"
  PayrollAdjustments }o..o| PayrollRuns : "processed in"
  Employees ||..o{ Loans : takes
  Loans ||--o{ LoanRepayments : "instalments"
  LoanRepayments }o..o| PayrollRuns : "deducted in"
  PayrollRuns ||..o| WorkflowInstances : "approved via"
```

## Assets and service requests

```mermaid
erDiagram
  AssetCategories ||..o{ Assets : classifies
  Assets ||--o{ AssetAssignments : "custody history"
  Assets ||--o{ MaintenanceRecords : has
  Employees ||..o{ AssetAssignments : holds
  Employees ||..o{ AssetRequests : raises
  RequestTypes ||..o{ ServiceRequests : "of type"
  Employees ||..o{ ServiceRequests : raises
  DocumentTemplates ||..o{ LetterRequests : "rendered from"
  Employees ||..o{ LetterRequests : requests
```

## Workflow

```mermaid
erDiagram
  WorkflowDefinitions ||--o{ WorkflowStepDefinitions : "steps / parallel lanes"
  WorkflowDefinitions ||..o{ WorkflowInstances : "instantiated as"
  WorkflowInstances ||--o{ WorkflowTasks : "approver tasks"
  WorkflowInstances ||--o{ WorkflowHistoryEntries : "audit trail"
  Users ||..o{ WorkflowTasks : "assigned to"
  Users ||..o{ ApprovalDelegations : "delegates to"
```

Each instance points back to its subject (a leave request, payroll run, loan and so on) through `SubjectType` + `SubjectId`.

## Security, tenancy and platform

```mermaid
erDiagram
  Plans ||--o{ PlanPrices : "per currency / cycle"
  Plans ||..o{ Subscriptions : "subscribed to"
  Tenants ||..|| Subscriptions : has
  Subscriptions ||..o{ Invoices : bills
  Invoices ||--o{ InvoiceLines : contains

  Users ||--o{ UserClaims : has
  Users ||--o{ UserLogins : "external logins"
  Users ||--o{ UserTokens : has
  Users ||..o{ RefreshTokens : "token families"
  Users ||..o{ LoginHistory : "sign-ins"
  UserGroups ||--o{ GroupPermissions : grants
  UserGroups ||--o{ UserGroupMembers : "members (with data scope)"
  Users ||..o{ UserGroupMembers : "belongs to"
  Tenants ||..o{ ApiKeys : issues
```

## Configuration, analytics and integration

| Area | Tables |
|---|---|
| Configuration | `ExchangeRates`, `SettingDefinitions`, `SettingValues`, `MenuItems`, `FormLayouts`, `CustomFieldDefinitions`, `LookupTypes` → `LookupValues`, `NumberSequences`, `BusinessRuleDefinitions`, `NotificationTemplates`, `DocumentTemplates`, `TranslationOverrides`, `Countries` |
| Analytics | `ReportDefinitions` → `ReportSubscriptions`, `Dashboards` → `DashboardWidgets`, `ListViews` |
| Notifications | `Notifications`, `PushSubscriptions`, `Announcements` |
| Files and jobs | `StoredFiles`, `ImportJobs`, `ExportJobs` |
| Privacy | `ConsentRecords`, `DataSubjectRequests` |
| Integration | `OutboxMessages`, `WebhookSubscriptions` → `WebhookDeliveries`, `IdempotencyRecords` (payment webhooks) |
| Audit | `AuditLogs`, `LoginHistory` (tenant-filtered; rows written outside any tenant are visible only to the platform) |
| Identity (ASP.NET) | `Users`, `Roles`, `UserRoles`, `RoleClaims`, `UserClaims`, `UserLogins`, `UserTokens` |

## Migrations

```bash
dotnet tool install --global dotnet-ef        # once
# SQL Server
dotnet ef migrations add <Name> -p src/HCM.Infrastructure -s src/HCM.API -o Persistence/Migrations
dotnet ef migrations script --idempotent -p src/HCM.Infrastructure -s src/HCM.API -o migrate.sql

# PostgreSQL (add the same migration here, so both providers stay in step)
dotnet ef migrations add <Name> -p src/HCM.Migrations.PostgreSql -s src/HCM.Migrations.PostgreSql -o Migrations
dotnet ef migrations script --idempotent -p src/HCM.Migrations.PostgreSql -s src/HCM.Migrations.PostgreSql -o migrate-postgresql.sql
```

Report datasets are written once, in T-SQL. On PostgreSQL the report engine translates them (`PostgreSqlTranslator`) before running them; the integration suite runs every dataset on both databases.

The API applies pending migrations at start-up (`Database:AutoMigrate`, `true` in `appsettings.json`). For controlled production roll-outs, set it to `false` and apply the idempotent script instead.
