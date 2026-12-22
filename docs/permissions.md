# Permission matrix

Permissions follow the form `Module.Entity.Action` and are defined in one place,
[`src/HCM.Domain/Security/Permissions.cs`](../src/HCM.Domain/Security/Permissions.cs).
The frontend copy (`web/src/utils/permissions.ts`) is checked against it by a web contract test.

## How access is decided

1. **Module gate.** Each protected request declares a module with `[RequireModule]`. If the tenant's subscription plan does not include that module, the call returns `403`.
2. **Permission.** Each protected request declares `[RequirePermission]`. A user's permissions are the union of the grants of all their user groups.
3. **Data scope.** Each group membership carries a data scope, which defaults to the group's scope: `Own`, `Team` (direct and indirect reports), `Department`, `LegalEntity`, `Country` or `All`. Lists are filtered to the widest scope the user holds. Reading or changing a single employee outside that scope returns `403`.
4. **Field masking.** Sensitive field groups (`salary`, `bank`, `nationalId`, `personal`) are masked in API responses. A field is shown when it is the user's own record, when one of their groups unmasks that field group, or (for salary and bank) when they hold `Employee.Salary.View` / `Employee.Bank.View`.

Special users:

- **Tenant administrators** (`IsTenantAdmin`) hold every non-platform permission at `All` scope. Every tenant keeps at least one active tenant admin; the API refuses to deactivate or demote the last one.
- **Platform administrators** (`IsPlatformAdmin`) belong to no tenant. They sign in with the organization field left empty and hold only the `Platform.*` permissions. The first one is created from `Platform:AdminEmail` / `Platform:AdminPassword` (see [operations](operations.md)).
- **API keys** act as a tenant user with the scopes chosen when the key was issued (`X-Api-Key` header, needs the `api` module).

## Default groups

Every new tenant is provisioned with these system groups. Tenant admins can change their grants or add groups in **Administration → Groups & permissions**.

| Group | Data scope | Unmasked fields |
|---|---|---|
| EMPLOYEE (Employees) | Own | — |
| MANAGER (Line managers) | Team | — |
| HR (HR administrators) | All | salary, bank, nationalId, personal |
| PAYROLL (Payroll team) | All | salary, bank |
| FINANCE (Finance approvers) | All | salary |
| IT_ASSETS (IT & asset management) | All | — |
| AUDITOR (Auditors (read-only)) | All | — |

| Permission | EMPLOYEE | MANAGER | HR | PAYROLL | FINANCE | IT_ASSETS | AUDITOR |
|---|:-:|:-:|:-:|:-:|:-:|:-:|:-:|
| `Ess.Profile.View` | ✔ |  |  |  |  |  |  |
| `Ess.Profile.Edit` | ✔ |  |  |  |  |  |  |
| `Ess.Payslip.View` | ✔ |  |  |  |  |  |  |
| `Ess.Request.Create` | ✔ |  |  |  |  |  |  |
| `Ess.Document.View` | ✔ |  |  |  |  |  |  |
| `Employee.Record.View` |  | ✔ | ✔ | ✔ |  | ✔ | ✔ |
| `Employee.Record.Create` |  |  | ✔ |  |  |  |  |
| `Employee.Record.Edit` |  |  | ✔ |  |  |  |  |
| `Employee.Record.Delete` |  |  | ✔ |  |  |  |  |
| `Employee.Lifecycle.Transfer` |  |  | ✔ |  |  |  |  |
| `Employee.Lifecycle.Promote` |  |  | ✔ |  |  |  |  |
| `Employee.Lifecycle.Terminate` |  |  | ✔ |  |  |  |  |
| `Employee.Lifecycle.ConfirmProbation` |  |  | ✔ |  |  |  |  |
| `Employee.Salary.View` |  |  | ✔ | ✔ |  |  |  |
| `Employee.Salary.Edit` |  |  | ✔ | ✔ |  |  |  |
| `Employee.Bank.View` |  |  | ✔ | ✔ |  |  |  |
| `Employee.Bank.Edit` |  |  | ✔ |  |  |  |  |
| `Employee.Document.Manage` |  |  | ✔ |  |  |  |  |
| `Employee.Record.Import` |  |  | ✔ |  |  |  |  |
| `Employee.Record.Export` |  |  | ✔ |  |  |  |  |
| `Employee.Change.Approve` |  |  | ✔ |  |  |  |  |
| `Organization.Structure.View` | ✔ |  | ✔ |  |  |  | ✔ |
| `Organization.Structure.Manage` |  |  | ✔ |  |  |  |  |
| `Organization.CustomField.Manage` |  |  | ✔ |  |  |  |  |
| `Leave.Request.Create` | ✔ |  |  |  |  |  |  |
| `Leave.Request.View` | ✔ | ✔ | ✔ |  |  |  | ✔ |
| `Leave.Request.Approve` |  | ✔ | ✔ |  |  |  |  |
| `Leave.Request.Cancel` | ✔ |  |  |  |  |  |  |
| `Leave.Balance.View` | ✔ | ✔ | ✔ | ✔ |  |  | ✔ |
| `Leave.Balance.Adjust` |  |  | ✔ |  |  |  |  |
| `Leave.Type.Manage` |  |  | ✔ |  |  |  |  |
| `Leave.Policy.Manage` |  |  | ✔ |  |  |  |  |
| `Leave.Holiday.Manage` |  |  | ✔ |  |  |  |  |
| `Leave.Accrual.Run` |  |  | ✔ |  |  |  |  |
| `Attendance.Punch.Create` | ✔ |  |  |  |  |  |  |
| `Attendance.Record.View` | ✔ | ✔ | ✔ | ✔ |  |  | ✔ |
| `Attendance.Record.Edit` |  |  | ✔ |  |  |  |  |
| `Attendance.Regularization.Create` | ✔ |  |  |  |  |  |  |
| `Attendance.Regularization.Approve` |  | ✔ | ✔ |  |  |  |  |
| `Attendance.Shift.Manage` |  |  | ✔ |  |  |  |  |
| `Attendance.Roster.Manage` |  |  | ✔ |  |  |  |  |
| `Attendance.Roster.Override` |  |  | ✔ |  |  |  |  |
| `Attendance.Overtime.Approve` |  | ✔ | ✔ |  |  |  |  |
| `Attendance.Record.Import` |  |  | ✔ |  |  |  |  |
| `Attendance.Timesheet.Submit` | ✔ |  |  |  |  |  |  |
| `Attendance.Timesheet.Approve` |  | ✔ |  |  |  |  |  |
| `Payroll.Run.View` |  |  |  | ✔ | ✔ |  | ✔ |
| `Payroll.Run.Calculate` |  |  |  | ✔ |  |  |  |
| `Payroll.Run.Approve` |  |  |  |  | ✔ |  |  |
| `Payroll.Run.Lock` |  |  |  | ✔ |  |  |  |
| `Payroll.Run.Publish` |  |  |  | ✔ |  |  |  |
| `Payroll.Component.Manage` |  |  |  | ✔ |  |  |  |
| `Payroll.Structure.Manage` |  |  |  | ✔ |  |  |  |
| `Payroll.Adjustment.Manage` |  |  |  | ✔ |  |  |  |
| `Payroll.Loan.Manage` |  |  |  | ✔ |  |  |  |
| `Payroll.Run.Export` |  |  |  | ✔ | ✔ |  |  |
| `Payroll.Settlement.Manage` |  |  |  | ✔ |  |  |  |
| `Asset.Register.View` |  |  |  |  | ✔ | ✔ | ✔ |
| `Asset.Register.Manage` |  |  |  |  |  | ✔ |  |
| `Asset.Assignment.Assign` |  |  |  |  |  | ✔ |  |
| `Asset.Request.Create` | ✔ |  |  |  |  |  |  |
| `Asset.Request.Approve` |  | ✔ |  |  |  | ✔ |  |
| `Asset.Category.Manage` |  |  |  |  |  | ✔ |  |
| `Asset.Register.Dispose` |  |  |  |  |  | ✔ |  |
| `Workflow.Definition.Manage` |  |  |  |  |  |  |  |
| `Workflow.Instance.ViewAll` |  |  | ✔ |  |  |  | ✔ |
| `Workflow.Instance.Admin` |  |  |  |  |  |  |  |
| `Workflow.Delegation.Manage` |  |  | ✔ |  |  |  |  |
| `Report.Definition.View` |  | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| `Report.Definition.Build` |  |  | ✔ |  |  |  |  |
| `Report.Definition.Publish` |  |  |  |  |  |  |  |
| `Report.Definition.Export` |  | ✔ | ✔ | ✔ | ✔ | ✔ |  |
| `Report.Subscription.Manage` |  |  | ✔ |  |  |  |  |
| `Dashboard.Dashboard.View` | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ |
| `Dashboard.Dashboard.Customize` | ✔ |  | ✔ |  |  |  |  |
| `Dashboard.Dashboard.Publish` |  |  | ✔ |  |  |  |  |
| `Security.User.View` |  |  | ✔ |  |  |  | ✔ |
| `Security.User.Manage` |  |  |  |  |  |  |  |
| `Security.Group.Manage` |  |  |  |  |  |  |  |
| `Security.ApiKey.Manage` |  |  |  |  |  |  |  |
| `Security.Audit.View` |  |  |  |  |  |  | ✔ |
| `Security.Policy.Manage` |  |  |  |  |  |  |  |
| `Settings.Configuration.View` |  |  | ✔ |  |  |  | ✔ |
| `Settings.Configuration.Manage` |  |  |  |  |  |  |  |
| `Settings.Menu.Manage` |  |  |  |  |  |  |  |
| `Settings.Form.Manage` |  |  | ✔ |  |  |  |  |
| `Settings.Lookup.Manage` |  |  | ✔ |  |  |  |  |
| `Settings.Template.Manage` |  |  | ✔ |  |  |  |  |
| `Settings.Branding.Manage` |  |  |  |  |  |  |  |
| `Settings.Rule.Manage` |  |  |  |  |  |  |  |
| `Settings.Sequence.Manage` |  |  |  |  |  |  |  |
| `Settings.Configuration.Import` |  |  |  |  |  |  |  |
| `Tenant.Profile.Manage` |  |  |  |  |  |  |  |
| `Tenant.Subscription.Manage` |  |  |  |  |  |  |  |
| `Tenant.Privacy.Manage` |  |  | ✔ |  |  |  |  |
| `Tenant.Webhook.Manage` |  |  |  |  |  |  |  |
| `Tenant.Announcement.Manage` |  |  | ✔ |  |  |  |  |
| `Platform.Tenant.Admin` |  |  |  |  |  |  |  |
| `Platform.Plan.Manage` |  |  |  |  |  |  |  |
| `Platform.Metrics.View` |  |  |  |  |  |  |  |

Permissions with no tick above (for example `Security.User.Manage`, `Settings.Branding.Manage`, `Tenant.Subscription.Manage`, `Workflow.Definition.Manage`) are held by tenant administrators only until a group is granted them.
`Platform.*` permissions can never be granted to a tenant group.
