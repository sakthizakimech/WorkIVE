using System.Reflection;

namespace HCM.Domain.Security;

/// <summary>Fine-grained permission catalog in Module.Entity.Action form.</summary>
public static class Permissions
{
    public static class Ess
    {
        public const string ProfileView = "Ess.Profile.View";
        public const string ProfileEdit = "Ess.Profile.Edit";
        public const string PayslipView = "Ess.Payslip.View";
        public const string RequestCreate = "Ess.Request.Create";
        public const string DocumentView = "Ess.Document.View";
    }
    public static class Employees
    {
        public const string View = "Employee.Record.View";
        public const string Create = "Employee.Record.Create";
        public const string Edit = "Employee.Record.Edit";
        public const string Delete = "Employee.Record.Delete";
        public const string Transfer = "Employee.Lifecycle.Transfer";
        public const string Promote = "Employee.Lifecycle.Promote";
        public const string Terminate = "Employee.Lifecycle.Terminate";
        public const string ConfirmProbation = "Employee.Lifecycle.ConfirmProbation";
        public const string SalaryView = "Employee.Salary.View";
        public const string SalaryEdit = "Employee.Salary.Edit";
        public const string BankView = "Employee.Bank.View";
        public const string BankEdit = "Employee.Bank.Edit";
        public const string DocumentManage = "Employee.Document.Manage";
        public const string Import = "Employee.Record.Import";
        public const string Export = "Employee.Record.Export";
        public const string ChangeApprove = "Employee.Change.Approve";
    }
    public static class Organization
    {
        public const string View = "Organization.Structure.View";
        public const string Manage = "Organization.Structure.Manage";
        public const string CustomFieldsManage = "Organization.CustomField.Manage";
    }
    public static class Leave
    {
        public const string RequestCreate = "Leave.Request.Create";
        public const string RequestView = "Leave.Request.View";
        public const string RequestApprove = "Leave.Request.Approve";
        public const string RequestCancel = "Leave.Request.Cancel";
        public const string BalanceView = "Leave.Balance.View";
        public const string BalanceAdjust = "Leave.Balance.Adjust";
        public const string TypeManage = "Leave.Type.Manage";
        public const string PolicyManage = "Leave.Policy.Manage";
        public const string HolidayManage = "Leave.Holiday.Manage";
        public const string AccrualRun = "Leave.Accrual.Run";
    }
    public static class Attendance
    {
        public const string Punch = "Attendance.Punch.Create";
        public const string View = "Attendance.Record.View";
        public const string Edit = "Attendance.Record.Edit";
        public const string RegularizeRequest = "Attendance.Regularization.Create";
        public const string RegularizeApprove = "Attendance.Regularization.Approve";
        public const string ShiftManage = "Attendance.Shift.Manage";
        public const string RosterManage = "Attendance.Roster.Manage";
        public const string RosterOverride = "Attendance.Roster.Override";
        public const string OvertimeApprove = "Attendance.Overtime.Approve";
        public const string Import = "Attendance.Record.Import";
        public const string TimesheetSubmit = "Attendance.Timesheet.Submit";
        public const string TimesheetApprove = "Attendance.Timesheet.Approve";
    }
    public static class Payroll
    {
        public const string View = "Payroll.Run.View";
        public const string Run = "Payroll.Run.Calculate";
        public const string Approve = "Payroll.Run.Approve";
        public const string Lock = "Payroll.Run.Lock";
        public const string Publish = "Payroll.Run.Publish";
        public const string ComponentManage = "Payroll.Component.Manage";
        public const string StructureManage = "Payroll.Structure.Manage";
        public const string AdjustmentManage = "Payroll.Adjustment.Manage";
        public const string LoanManage = "Payroll.Loan.Manage";
        public const string Export = "Payroll.Run.Export";
        public const string SettlementManage = "Payroll.Settlement.Manage";
        public const string TaxProfileManage = "Payroll.TaxProfile.Manage";
    }
    public static class Assets
    {
        public const string View = "Asset.Register.View";
        public const string Manage = "Asset.Register.Manage";
        public const string Assign = "Asset.Assignment.Assign";
        public const string RequestCreate = "Asset.Request.Create";
        public const string RequestApprove = "Asset.Request.Approve";
        public const string CategoryManage = "Asset.Category.Manage";
        public const string Dispose = "Asset.Register.Dispose";
    }
    public static class Workflow
    {
        public const string Design = "Workflow.Definition.Manage";
        public const string ViewAll = "Workflow.Instance.ViewAll";
        public const string Admin = "Workflow.Instance.Admin";
        public const string Delegate = "Workflow.Delegation.Manage";
    }
    public static class Reports
    {
        public const string View = "Report.Definition.View";
        public const string Build = "Report.Definition.Build";
        public const string Publish = "Report.Definition.Publish";
        public const string Export = "Report.Definition.Export";
        public const string Schedule = "Report.Subscription.Manage";
    }
    public static class Dashboards
    {
        public const string View = "Dashboard.Dashboard.View";
        public const string Customize = "Dashboard.Dashboard.Customize";
        public const string Publish = "Dashboard.Dashboard.Publish";
    }
    public static class Security
    {
        public const string UsersView = "Security.User.View";
        public const string UsersManage = "Security.User.Manage";
        public const string GroupsManage = "Security.Group.Manage";
        public const string ApiKeysManage = "Security.ApiKey.Manage";
        public const string AuditView = "Security.Audit.View";
        public const string PoliciesManage = "Security.Policy.Manage";
    }
    public static class Settings
    {
        public const string View = "Settings.Configuration.View";
        public const string Manage = "Settings.Configuration.Manage";
        public const string MenuManage = "Settings.Menu.Manage";
        public const string FormManage = "Settings.Form.Manage";
        public const string LookupManage = "Settings.Lookup.Manage";
        public const string TemplateManage = "Settings.Template.Manage";
        public const string BrandingManage = "Settings.Branding.Manage";
        public const string RuleManage = "Settings.Rule.Manage";
        public const string SequenceManage = "Settings.Sequence.Manage";
        public const string Import = "Settings.Configuration.Import";
    }
    public static class Tenant
    {
        public const string Manage = "Tenant.Profile.Manage";
        public const string Billing = "Tenant.Subscription.Manage";
        public const string Privacy = "Tenant.Privacy.Manage";
        public const string Webhooks = "Tenant.Webhook.Manage";
        public const string Announcements = "Tenant.Announcement.Manage";
    }
    public static class Platform
    {
        public const string Admin = "Platform.Tenant.Admin";
        public const string Plans = "Platform.Plan.Manage";
        public const string Metrics = "Platform.Metrics.View";
    }

    private static readonly Lazy<IReadOnlyList<PermissionInfo>> _all = new(() =>
        typeof(Permissions).GetNestedTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(f => (string)f.GetRawConstantValue()!))
            .Select(PermissionInfo.Parse)
            .ToList());

    public static IReadOnlyList<PermissionInfo> All => _all.Value;
    public static bool Exists(string code) => All.Any(p => p.Code == code);

    /// <summary>Permissions that only the platform (super admin) holds; never assignable to tenant groups.</summary>
    public static bool IsPlatformPermission(string code) => code.StartsWith("Platform.", StringComparison.Ordinal);
}

public sealed record PermissionInfo(string Code, string Module, string Entity, string Action)
{
    public static PermissionInfo Parse(string code)
    {
        var parts = code.Split('.');
        return new PermissionInfo(code, parts[0], parts.Length > 1 ? parts[1] : "", parts.Length > 2 ? parts[2] : "");
    }
}
