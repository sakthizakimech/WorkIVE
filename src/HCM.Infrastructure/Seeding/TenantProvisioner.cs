using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Assets;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Payroll;
using HCM.Domain.Requests;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Domain.Workflow;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HCM.Infrastructure.Seeding;

/// <summary>
/// Seeds a new tenant's working defaults. Country-specific content (leave types, holidays, pay components) is added per country
/// and can be added later for further countries with <see cref="AddCountryAsync"/>. Every step skips what already exists.
/// </summary>
public sealed class TenantProvisioner(HcmDbContext db, IUnitOfWork uow, ITenantContext tenantContext) : ITenantProvisioner
{
    private static LocalizedText L(string en, string ar) => LocalizedText.Of(en, ar);

    public async Task ProvisionAsync(Guid tenantId, string countryCode, string baseCurrency, CancellationToken ct)
    {
        using var scope = tenantContext.BeginScope(tenantId);
        await SeedGroupsAsync(tenantId, ct);
        await SeedSequencesAsync(tenantId, ct);
        await SeedLookupsAsync(tenantId, ct);
        await SeedRequestTypesAsync(tenantId, ct);
        await SeedLetterTemplatesAsync(tenantId, ct);
        await SeedAssetCategoriesAsync(tenantId, ct);
        await SeedWorkflowsAsync(tenantId, ct);
        await SeedCommonLeaveTypesAsync(tenantId, ct);
        await SeedShiftsAsync(tenantId, countryCode, ct);
        foreach (var r in PermissionRollouts) db.Add(TenantUpgrade.Applied(tenantId, r.Key)); // new tenants get them from Groups
        await uow.SaveChangesAsync(ct);
        await AddCountryAsync(tenantId, countryCode, ct);
    }

    /// <summary>
    /// Permissions granted to system groups after tenants already existed. Each is applied once per tenant and recorded,
    /// so an administrator who later removes one from a group keeps it removed. Add new entries at the end.
    /// </summary>
    internal static readonly (string Key, string Group, string[] Permissions)[] PermissionRollouts =
    [
        ("2026-12-payroll-tax-profiles", GroupCodes.Payroll, [Permissions.Payroll.TaxProfileManage]),
        (RosterRollout, GroupCodes.Hr, [Permissions.Attendance.RosterOverride]),
    ];

    public async Task UpgradeAsync(Guid tenantId, CancellationToken ct)
    {
        using var scope = tenantContext.BeginScope(tenantId);
        var applied = await db.Set<TenantUpgrade>().Where(u => u.TenantId == tenantId).Select(u => u.Key).ToListAsync(ct);
        var pending = PermissionRollouts.Where(r => !applied.Contains(r.Key)).ToList();
        if (pending.Count == 0) return;
        var codes = pending.Select(p => p.Group).Distinct().ToList();
        var groups = await db.Set<UserGroup>().Include(g => g.Permissions).Where(g => g.TenantId == tenantId && g.IsSystem && codes.Contains(g.Code)).ToListAsync(ct);
        foreach (var r in pending)
        {
            groups.FirstOrDefault(g => g.Code == r.Group)?.GrantPermissions(r.Permissions);
            db.Add(TenantUpgrade.Applied(tenantId, r.Key));
        }
        if (pending.Any(p => p.Key == RosterRollout)) await UpgradeOvertimePayAsync(tenantId, ct);
        await uow.SaveChangesAsync(ct);
    }

    private const string RosterRollout = "2026-12-roster-override";
    private const string OvertimeFormulaBeforeNightRate =
        "Round(MONTHLY_BASIC / OT_DIVISOR * (OT_HOURS * OT_RATE + OT_HOURS_WEEKEND * OT_RATE_WEEKEND + OT_HOURS_HOLIDAY * OT_RATE_HOLIDAY), 2)";
    private const string OvertimeFormula =
        "Round(MONTHLY_BASIC / OT_DIVISOR * (OT_HOURS * OT_RATE + OT_HOURS_WEEKEND * OT_RATE_WEEKEND + OT_HOURS_HOLIDAY * OT_RATE_HOLIDAY + OT_NIGHT_EXTRA), 2)";

    /// <summary>Existing tenants: the standard overtime formula gains the night rate (one a tenant wrote themselves is left alone) and the shift allowance is added.</summary>
    private async Task UpgradeOvertimePayAsync(Guid tenantId, CancellationToken ct)
    {
        var components = await db.Set<PayComponent>().Where(c => c.TenantId == tenantId && (c.Code == "OT" || c.Code == "SHIFT_ALLOW")).ToListAsync(ct);
        if (components.FirstOrDefault(c => c.Code == "OT") is { Formula: OvertimeFormulaBeforeNightRate } ot) ot.ReplaceFormula(OvertimeFormula);
        if (components.Count == 0 || components.Any(c => c.Code == "SHIFT_ALLOW")) return;
        var allowance = PayComponent.Create(tenantId, "SHIFT_ALLOW", L("Shift allowance", "بدل المناوبة"), PayComponentType.Earning, CalculationMethod.Formula, "SHIFT_ALLOWANCE", null, null, 62, 62, false);
        allowance.Configure(taxable: true, recurring: true, prorated: false, gratuity: false, socialSecurity: false, showOnPayslip: true, RoundingRule.Nearest, 2, null, null);
        db.Add(allowance);
    }

    /// <summary>Adds the leave types, holiday calendar and pay components of a country the tenant operates in.</summary>
    public async Task AddCountryAsync(Guid tenantId, string countryCode, CancellationToken ct)
    {
        using var scope = tenantContext.BeginScope(tenantId);
        var code = countryCode.ToUpperInvariant();
        await SeedCountryLeaveAsync(tenantId, code, ct);
        await SeedHolidaysAsync(tenantId, code, ct);
        await SeedPayComponentsAsync(tenantId, code, ct);
        await uow.SaveChangesAsync(ct);
    }

    // ---------------- Security groups ----------------

    internal static class GroupCodes
    {
        public const string Employee = "EMPLOYEE";
        public const string Manager = "MANAGER";
        public const string Hr = "HR";
        public const string Payroll = "PAYROLL";
        public const string ItAssets = "IT_ASSETS";
        public const string Finance = "FINANCE";
        public const string Auditor = "AUDITOR";
    }

    internal static readonly (string Code, string En, string Ar, DataScope Scope, string[] Unmasked, string[] Permissions)[] Groups =
    [
        (GroupCodes.Employee, "Employees", "الموظفون", DataScope.Own, [],
        [
            Permissions.Ess.ProfileView, Permissions.Ess.ProfileEdit, Permissions.Ess.PayslipView, Permissions.Ess.RequestCreate, Permissions.Ess.DocumentView,
            Permissions.Leave.RequestCreate, Permissions.Leave.RequestView, Permissions.Leave.RequestCancel, Permissions.Leave.BalanceView,
            Permissions.Attendance.Punch, Permissions.Attendance.View, Permissions.Attendance.RegularizeRequest, Permissions.Attendance.TimesheetSubmit,
            Permissions.Assets.RequestCreate, Permissions.Dashboards.View, Permissions.Dashboards.Customize, Permissions.Organization.View
        ]),
        (GroupCodes.Manager, "Line managers", "المدراء المباشرون", DataScope.Team, [],
        [
            Permissions.Employees.View, Permissions.Leave.RequestView, Permissions.Leave.RequestApprove, Permissions.Leave.BalanceView,
            Permissions.Attendance.View, Permissions.Attendance.RegularizeApprove, Permissions.Attendance.OvertimeApprove, Permissions.Attendance.TimesheetApprove,
            Permissions.Assets.RequestApprove, Permissions.Reports.View, Permissions.Reports.Export, Permissions.Dashboards.View
        ]),
        (GroupCodes.Hr, "HR administrators", "مسؤولو الموارد البشرية", DataScope.All, ["salary", "bank", "nationalId", "personal"],
        [
            Permissions.Employees.View, Permissions.Employees.Create, Permissions.Employees.Edit, Permissions.Employees.Delete, Permissions.Employees.Transfer,
            Permissions.Employees.Promote, Permissions.Employees.Terminate, Permissions.Employees.ConfirmProbation, Permissions.Employees.SalaryView,
            Permissions.Employees.SalaryEdit, Permissions.Employees.BankView, Permissions.Employees.BankEdit, Permissions.Employees.DocumentManage,
            Permissions.Employees.Import, Permissions.Employees.Export, Permissions.Employees.ChangeApprove,
            Permissions.Organization.View, Permissions.Organization.Manage, Permissions.Organization.CustomFieldsManage,
            Permissions.Leave.RequestView, Permissions.Leave.RequestApprove, Permissions.Leave.BalanceView, Permissions.Leave.BalanceAdjust,
            Permissions.Leave.TypeManage, Permissions.Leave.PolicyManage, Permissions.Leave.HolidayManage, Permissions.Leave.AccrualRun,
            Permissions.Attendance.View, Permissions.Attendance.Edit, Permissions.Attendance.RegularizeApprove, Permissions.Attendance.ShiftManage,
            Permissions.Attendance.RosterManage, Permissions.Attendance.RosterOverride, Permissions.Attendance.OvertimeApprove, Permissions.Attendance.Import,
            Permissions.Workflow.ViewAll, Permissions.Workflow.Delegate, Permissions.Reports.View, Permissions.Reports.Build, Permissions.Reports.Export,
            Permissions.Reports.Schedule, Permissions.Dashboards.View, Permissions.Dashboards.Customize, Permissions.Dashboards.Publish,
            Permissions.Settings.View, Permissions.Settings.FormManage, Permissions.Settings.TemplateManage, Permissions.Settings.LookupManage,
            Permissions.Tenant.Announcements, Permissions.Tenant.Privacy, Permissions.Security.UsersView
        ]),
        (GroupCodes.Payroll, "Payroll team", "فريق الرواتب", DataScope.All, ["salary", "bank"],
        [
            Permissions.Employees.View, Permissions.Employees.SalaryView, Permissions.Employees.SalaryEdit, Permissions.Employees.BankView,
            Permissions.Payroll.View, Permissions.Payroll.Run, Permissions.Payroll.Lock, Permissions.Payroll.Publish, Permissions.Payroll.ComponentManage,
            Permissions.Payroll.StructureManage, Permissions.Payroll.AdjustmentManage, Permissions.Payroll.LoanManage, Permissions.Payroll.Export,
            Permissions.Payroll.SettlementManage, Permissions.Payroll.TaxProfileManage, Permissions.Leave.BalanceView, Permissions.Attendance.View,
            Permissions.Reports.View, Permissions.Reports.Export, Permissions.Dashboards.View
        ]),
        (GroupCodes.Finance, "Finance approvers", "اعتماد المالية", DataScope.All, ["salary"],
        [
            Permissions.Payroll.View, Permissions.Payroll.Approve, Permissions.Payroll.Export, Permissions.Assets.View,
            Permissions.Reports.View, Permissions.Reports.Export, Permissions.Dashboards.View
        ]),
        (GroupCodes.ItAssets, "IT & asset management", "تقنية المعلومات والأصول", DataScope.All, [],
        [
            Permissions.Employees.View, Permissions.Assets.View, Permissions.Assets.Manage, Permissions.Assets.Assign, Permissions.Assets.RequestApprove,
            Permissions.Assets.CategoryManage, Permissions.Assets.Dispose, Permissions.Reports.View, Permissions.Reports.Export, Permissions.Dashboards.View
        ]),
        (GroupCodes.Auditor, "Auditors (read-only)", "المدققون (قراءة فقط)", DataScope.All, [],
        [
            Permissions.Employees.View, Permissions.Organization.View, Permissions.Leave.RequestView, Permissions.Leave.BalanceView,
            Permissions.Attendance.View, Permissions.Payroll.View, Permissions.Assets.View, Permissions.Workflow.ViewAll,
            Permissions.Security.AuditView, Permissions.Security.UsersView, Permissions.Settings.View, Permissions.Reports.View, Permissions.Dashboards.View
        ]),
    ];

    private async Task SeedGroupsAsync(Guid tenantId, CancellationToken ct)
    {
        var existing = await db.Set<UserGroup>().Where(g => g.TenantId == tenantId).Select(g => g.Code).ToListAsync(ct);
        foreach (var (code, en, ar, scope, unmasked, permissions) in Groups.Where(g => !existing.Contains(g.Code)))
        {
            var g = UserGroup.Create(tenantId, code, L(en, ar), scope, null, isSystem: true);
            g.Update(L(en, ar), null, scope, unmasked);
            g.SetPermissions(permissions);
            db.Add(g);
        }
    }

    // ---------------- Numbering ----------------

    private async Task SeedSequencesAsync(Guid tenantId, CancellationToken ct)
    {
        var existing = await db.Set<NumberSequence>().Where(s => s.TenantId == tenantId).Select(s => s.Code).ToListAsync(ct);
        (string Code, string Prefix, string Pattern, SequenceReset Reset)[] seqs =
        [
            ("EMPLOYEE", "EMP", "{PREFIX}-{SEQ:5}", SequenceReset.Never),
            ("CONTRACT", "CON", "{PREFIX}-{YYYY}-{SEQ:4}", SequenceReset.Yearly),
            ("ASSET", "AST", "{PREFIX}-{SEQ:5}", SequenceReset.Never),
            ("REQUEST", "REQ", "{PREFIX}-{YY}{MM}-{SEQ:4}", SequenceReset.Monthly),
        ];
        foreach (var s in seqs.Where(s => !existing.Contains(s.Code))) db.Add(NumberSequence.Create(tenantId, s.Code, s.Prefix, s.Pattern, s.Reset));
    }

    // ---------------- Lookups ----------------

    private async Task SeedLookupsAsync(Guid tenantId, CancellationToken ct)
    {
        var existing = await db.Set<LookupType>().Where(l => l.TenantId == tenantId).Select(l => l.Code).ToListAsync(ct);
        (string Code, string En, string Ar, (string Code, string En, string Ar)[] Values)[] lookups =
        [
            ("RELATIONSHIP", "Relationship", "صلة القرابة", [("SPOUSE", "Spouse", "الزوج/الزوجة"), ("CHILD", "Child", "الابن/الابنة"), ("FATHER", "Father", "الأب"), ("MOTHER", "Mother", "الأم"), ("SIBLING", "Sibling", "الأخ/الأخت"), ("OTHER", "Other", "أخرى")]),
            ("MARITAL_STATUS", "Marital status", "الحالة الاجتماعية", [("SINGLE", "Single", "أعزب"), ("MARRIED", "Married", "متزوج"), ("DIVORCED", "Divorced", "مطلق"), ("WIDOWED", "Widowed", "أرمل")]),
            ("BLOOD_GROUP", "Blood group", "فصيلة الدم", [("A+", "A+", "A+"), ("A-", "A-", "A-"), ("B+", "B+", "B+"), ("B-", "B-", "B-"), ("AB+", "AB+", "AB+"), ("AB-", "AB-", "AB-"), ("O+", "O+", "O+"), ("O-", "O-", "O-")]),
            ("TERMINATION_REASON", "Termination reason", "سبب انتهاء الخدمة", [("RESIGNATION", "Resignation", "استقالة"), ("TERMINATION", "Termination", "إنهاء خدمة"), ("END_OF_CONTRACT", "End of contract", "انتهاء العقد"), ("RETIREMENT", "Retirement", "تقاعد"), ("DEATH", "Death", "وفاة"), ("ABSCONDING", "Absconding", "انقطاع عن العمل")]),
            ("DOCUMENT_TYPE", "Document type", "نوع المستند", [("PASSPORT", "Passport", "جواز السفر"), ("VISA", "Residence visa", "تأشيرة الإقامة"), ("EMIRATES_ID", "Emirates ID", "الهوية الإماراتية"), ("LABOUR_CARD", "Labour card", "بطاقة العمل"), ("AADHAAR", "Aadhaar", "آدهار"), ("PAN", "PAN card", "بطاقة PAN"), ("DEGREE", "Degree certificate", "الشهادة الجامعية"), ("CONTRACT", "Employment contract", "عقد العمل"), ("OTHER", "Other", "أخرى")]),
            ("EDUCATION_LEVEL", "Education level", "المستوى التعليمي", [("HIGH_SCHOOL", "High school", "ثانوية"), ("DIPLOMA", "Diploma", "دبلوم"), ("BACHELOR", "Bachelor's", "بكالوريوس"), ("MASTER", "Master's", "ماجستير"), ("DOCTORATE", "Doctorate", "دكتوراه")]),
        ];
        foreach (var (code, en, ar, values) in lookups.Where(l => !existing.Contains(l.Code)))
        {
            var type = LookupType.Create(tenantId, code, L(en, ar), isSystem: true);
            var order = 0;
            foreach (var v in values) type.AddValue(v.Code, L(v.En, v.Ar), ++order);
            db.Add(type);
        }
    }

    // ---------------- Service desk ----------------

    private static string Form(params (string Key, string En, string Ar, string Type, bool Required)[] fields) =>
        JsonSerializer.Serialize(new { fields = fields.Select(f => new { key = f.Key, label = new { en = f.En, ar = f.Ar }, type = f.Type, required = f.Required }) });

    private async Task SeedRequestTypesAsync(Guid tenantId, CancellationToken ct)
    {
        var existing = await db.Set<RequestType>().Where(r => r.TenantId == tenantId).Select(r => r.Code).ToListAsync(ct);
        (string Code, string En, string Ar, string Category, string Icon, string Schema)[] types =
        [
            ("IT_SUPPORT", "IT support", "دعم تقني", "IT", "pi pi-desktop", Form(("subject", "Subject", "الموضوع", "text", true), ("details", "Details", "التفاصيل", "textarea", true), ("urgency", "Urgency", "الأولوية", "select", false))),
            ("ACCESS_CARD", "Access card", "بطاقة دخول", "Facilities", "pi pi-id-card", Form(("reason", "Reason", "السبب", "select", true), ("details", "Details", "التفاصيل", "textarea", false))),
            ("BUSINESS_CARD", "Business cards", "بطاقات العمل", "Facilities", "pi pi-book", Form(("quantity", "Quantity", "الكمية", "number", true), ("title", "Title on card", "المسمى على البطاقة", "text", true))),
            ("HR_QUERY", "HR query", "استفسار موارد بشرية", "HR", "pi pi-question-circle", Form(("subject", "Subject", "الموضوع", "text", true), ("question", "Question", "السؤال", "textarea", true))),
            ("TRAVEL", "Business travel", "سفر عمل", "Travel", "pi pi-send", Form(("destination", "Destination", "الوجهة", "text", true), ("from", "From", "من", "date", true), ("to", "To", "إلى", "date", true), ("purpose", "Purpose", "الغرض", "textarea", true))),
        ];
        foreach (var t in types.Where(t => !existing.Contains(t.Code))) db.Add(RequestType.Create(tenantId, t.Code, L(t.En, t.Ar), t.Category, t.Schema, t.Icon));
    }

    private const string LetterFooter = "<p>Sincerely,</p><p><b>Human Resources</b><br/>{{company.name}}</p>";

    private async Task SeedLetterTemplatesAsync(Guid tenantId, CancellationToken ct)
    {
        var existing = await db.Set<DocumentTemplate>().Where(d => d.TenantId == tenantId).Select(d => d.Code + "|" + d.Language).ToListAsync(ct);
        (string Code, string En, string Ar, string Lang, string Body)[] letters =
        [
            ("SALARY_CERT", "Salary certificate", "شهادة راتب", "en",
                "<p style=\"text-align:right\">Ref: {{letter.reference}}<br/>Date: {{letter.date}}</p><p>To: {{letter.addressee}}</p><h2>Salary certificate</h2>" +
                "<p>This is to certify that <b>{{employee.fullName}}</b> (Employee No. {{employee.number}}), holding nationality {{employee.nationality}}, has been employed with " +
                "{{company.name}} since {{employee.hireDate}} as <b>{{employee.jobTitle}}</b> in the {{employee.department}} department.</p>" +
                "<p>The employee's gross monthly salary is <b>{{salary.currency}} {{salary.monthlyGross}}</b> (annual {{salary.currency}} {{salary.annualGross}}).</p>" +
                "<p>This certificate is issued at the employee's request for the purpose of {{letter.purpose}} and carries no liability on the company.</p>" + LetterFooter),
            ("SALARY_CERT", "Salary certificate", "شهادة راتب", "ar",
                "<p>المرجع: {{letter.reference}}<br/>التاريخ: {{letter.date}}</p><p>إلى: {{letter.addressee}}</p><h2>شهادة راتب</h2>" +
                "<p>تشهد {{company.name}} بأن السيد/السيدة <b>{{employee.fullName}}</b> (الرقم الوظيفي {{employee.number}})، الجنسية {{employee.nationality}}، يعمل لديها منذ {{employee.hireDate}} " +
                "بوظيفة <b>{{employee.jobTitle}}</b> في قسم {{employee.department}}.</p><p>ويبلغ إجمالي راتبه الشهري <b>{{salary.monthlyGross}} {{salary.currency}}</b> (السنوي {{salary.annualGross}} {{salary.currency}}).</p>" +
                "<p>أُعطيت هذه الشهادة بناءً على طلبه لغرض {{letter.purpose}} دون أدنى مسؤولية على الشركة.</p><p>إدارة الموارد البشرية<br/>{{company.name}}</p>"),
            ("EMPLOYMENT_CERT", "Employment certificate", "شهادة عمل", "en",
                "<p style=\"text-align:right\">Ref: {{letter.reference}}<br/>Date: {{letter.date}}</p><p>To: {{letter.addressee}}</p><h2>To whom it may concern</h2>" +
                "<p>This is to certify that <b>{{employee.fullName}}</b> (Employee No. {{employee.number}}) has been working with {{company.name}} since {{employee.hireDate}} " +
                "and currently holds the position of <b>{{employee.jobTitle}}</b>.</p><p>This letter is issued for {{letter.purpose}}.</p>" + LetterFooter),
            ("EMPLOYMENT_CERT", "Employment certificate", "شهادة عمل", "ar",
                "<p>المرجع: {{letter.reference}}<br/>التاريخ: {{letter.date}}</p><h2>إلى من يهمه الأمر</h2>" +
                "<p>تشهد {{company.name}} بأن <b>{{employee.fullName}}</b> (الرقم الوظيفي {{employee.number}}) يعمل لديها منذ {{employee.hireDate}} ويشغل حاليًا وظيفة <b>{{employee.jobTitle}}</b>.</p>" +
                "<p>أُعطيت هذه الشهادة لغرض {{letter.purpose}}.</p><p>إدارة الموارد البشرية<br/>{{company.name}}</p>"),
            ("NOC", "No-objection certificate", "شهادة عدم ممانعة", "en",
                "<p style=\"text-align:right\">Ref: {{letter.reference}}<br/>Date: {{letter.date}}</p><p>To: {{letter.addressee}}</p><h2>No-objection certificate</h2>" +
                "<p>{{company.name}} has no objection to <b>{{employee.fullName}}</b>, {{employee.jobTitle}}, proceeding with {{letter.purpose}}. " +
                "The employee remains in our employment and is expected to resume duties as agreed.</p>" + LetterFooter),
            ("EXPERIENCE", "Experience letter", "شهادة خبرة", "en",
                "<p style=\"text-align:right\">Ref: {{letter.reference}}<br/>Date: {{letter.date}}</p><h2>Experience letter</h2>" +
                "<p>This is to certify that <b>{{employee.fullName}}</b> was employed with {{company.name}} from {{employee.hireDate}}{{#if employee.lastWorkingDate}} to {{employee.lastWorkingDate}}{{/if}}, " +
                "last serving as <b>{{employee.jobTitle}}</b> ({{employee.serviceYears}} years of service).</p><p>We wish them every success in the future.</p>" + LetterFooter),
        ];
        var mergeFields = new[] { "employee.fullName", "employee.number", "employee.jobTitle", "employee.department", "employee.hireDate", "employee.nationality",
            "employee.lastWorkingDate", "employee.serviceYears", "company.name", "company.address", "letter.reference", "letter.date", "letter.addressee", "letter.purpose",
            "salary.currency", "salary.monthlyGross", "salary.annualGross" };
        foreach (var l in letters.Where(l => !existing.Contains(l.Code + "|" + l.Lang)))
        {
            var t = DocumentTemplate.Create(tenantId, l.Code, L(l.En, l.Ar), "letter", l.Lang, l.Body, mergeFields.Where(f => l.Body.Contains("{{" + f + "}}")));
            // Employment and experience letters carry no sensitive data and are issued instantly.
            var instant = l.Code is "EMPLOYMENT_CERT" or "EXPERIENCE";
            t.Update(L(l.En, l.Ar), l.Body, mergeFields.Where(f => l.Body.Contains("{{" + f + "}}")), requiresApproval: !instant, requiresSignature: false, ess: true, isActive: true);
            db.Add(t);
        }
    }

    // ---------------- Assets ----------------

    private async Task SeedAssetCategoriesAsync(Guid tenantId, CancellationToken ct)
    {
        var existing = await db.Set<AssetCategory>().Where(a => a.TenantId == tenantId).Select(a => a.Code).ToListAsync(ct);
        (string Code, string En, string Ar, DepreciationMethod Method, int Months, decimal Salvage, string Icon)[] cats =
        [
            ("LAPTOP", "Laptops", "أجهزة الحاسوب المحمولة", DepreciationMethod.StraightLine, 36, 5, "pi pi-desktop"),
            ("PHONE", "Mobile phones", "الهواتف المحمولة", DepreciationMethod.StraightLine, 24, 0, "pi pi-mobile"),
            ("MONITOR", "Monitors", "الشاشات", DepreciationMethod.StraightLine, 48, 0, "pi pi-tablet"),
            ("VEHICLE", "Vehicles", "المركبات", DepreciationMethod.DecliningBalance, 60, 15, "pi pi-car"),
            ("FURNITURE", "Furniture", "الأثاث", DepreciationMethod.StraightLine, 84, 0, "pi pi-inbox"),
            ("ACCESS_CARD", "Access cards", "بطاقات الدخول", DepreciationMethod.None, 0, 0, "pi pi-id-card"),
            ("SIM", "SIM cards", "شرائح الاتصال", DepreciationMethod.None, 0, 0, "pi pi-wifi"),
        ];
        foreach (var c in cats.Where(c => !existing.Contains(c.Code))) db.Add(AssetCategory.Create(tenantId, c.Code, L(c.En, c.Ar), c.Method, c.Months, c.Salvage, c.Icon));
    }

    // ---------------- Workflows ----------------

    private static WorkflowStepInput Step(int seq, string name, ApproverType type, string? value = null, int? slaHours = 48,
        SlaBreachAction action = SlaBreachAction.Escalate, ApproverType? escalateType = ApproverType.NthLevelManager, string? escalateValue = "2", string? condition = null) =>
        new(seq, name, type, value, ApprovalMode.AnyOne, condition, slaHours, slaHours is null ? SlaBreachAction.Notify : action,
            slaHours is null ? null : escalateType, slaHours is null ? null : escalateValue, AllowDelegation: true, SkipIfApproverIsInitiator: true, RequireComment: false, NodeId: $"n{seq}");

    private async Task SeedWorkflowsAsync(Guid tenantId, CancellationToken ct)
    {
        var existing = await db.Set<WorkflowDefinition>().Where(w => w.TenantId == tenantId).Select(w => w.Code).ToListAsync(ct);
        var hr = ApproverType.Role;
        (string Code, string Name, string Subject, WorkflowStepInput[] Steps)[] flows =
        [
            ("LEAVE", "Leave approval", WorkflowSubjectTypes.LeaveRequest,
            [
                Step(1, "Line manager", ApproverType.LineManager),
                // Long absences also go to HR.
                Step(2, "HR review", hr, TenantProvisioner.GroupCodes.Hr, 48, SlaBreachAction.Notify, null, null, "days > 10")
            ]),
            ("REGULARIZATION", "Attendance regularization", WorkflowSubjectTypes.AttendanceRegularization, [Step(1, "Line manager", ApproverType.LineManager, slaHours: 72)]),
            ("OVERTIME", "Overtime approval", WorkflowSubjectTypes.OvertimeRequest, [Step(1, "Line manager", ApproverType.LineManager)]),
            ("EMPLOYEE_CHANGE", "Profile change approval", WorkflowSubjectTypes.EmployeeChange, [Step(1, "HR", hr, GroupCodes.Hr, 72, SlaBreachAction.Notify, null, null)]),
            ("ASSET_REQUEST", "Asset request", WorkflowSubjectTypes.AssetRequest,
                [Step(1, "Line manager", ApproverType.LineManager), Step(2, "IT & assets", hr, GroupCodes.ItAssets, 72, SlaBreachAction.Notify, null, null)]),
            ("LETTER", "Letter request", WorkflowSubjectTypes.LetterRequest, [Step(1, "HR", hr, GroupCodes.Hr, 24, SlaBreachAction.Notify, null, null)]),
            ("SERVICE", "Service request", WorkflowSubjectTypes.ServiceRequest, [Step(1, "HR service desk", hr, GroupCodes.Hr, 48, SlaBreachAction.Notify, null, null)]),
            ("PAYROLL", "Payroll approval", WorkflowSubjectTypes.PayrollRun,
                [Step(1, "Payroll review", hr, GroupCodes.Payroll, 24, SlaBreachAction.Notify, null, null), Step(2, "Finance approval", hr, GroupCodes.Finance, 48, SlaBreachAction.Notify, null, null)]),
            ("LOAN", "Loan / advance", WorkflowSubjectTypes.Loan,
                [Step(1, "Line manager", ApproverType.LineManager), Step(2, "Payroll", hr, GroupCodes.Payroll, 72, SlaBreachAction.Notify, null, null)]),
            ("ENCASHMENT", "Leave encashment", WorkflowSubjectTypes.LeaveEncashment,
                [Step(1, "HR", hr, GroupCodes.Hr, 72, SlaBreachAction.Notify, null, null), Step(2, "Payroll", hr, GroupCodes.Payroll, 72, SlaBreachAction.Notify, null, null)]),
            ("OFFBOARDING", "Offboarding clearance", WorkflowSubjectTypes.Offboarding,
                [Step(1, "Line manager", ApproverType.LineManager), Step(2, "IT & assets clearance", hr, GroupCodes.ItAssets, 72, SlaBreachAction.Notify, null, null),
                 Step(3, "HR", hr, GroupCodes.Hr, 72, SlaBreachAction.Notify, null, null)]),
        ];
        foreach (var f in flows.Where(f => !existing.Contains(f.Code)))
        {
            var def = WorkflowDefinition.Create(tenantId, f.Code, f.Name, f.Subject);
            def.DefineSteps(f.Steps, Designer(f.Steps));
            db.Add(def);
        }
    }

    /// <summary>Linear layout for the visual designer (start → steps → end).</summary>
    private static string Designer(IReadOnlyList<WorkflowStepInput> steps)
    {
        var nodes = new List<object> { new { id = "start", type = "start", position = new { x = 0, y = 0 } } };
        nodes.AddRange(steps.Select((s, i) => (object)new { id = s.NodeId, type = "approval", position = new { x = 0, y = (i + 1) * 120 }, data = new { label = s.Name } }));
        nodes.Add(new { id = "end", type = "end", position = new { x = 0, y = (steps.Count + 1) * 120 } });
        var ids = new[] { "start" }.Concat(steps.Select(s => s.NodeId!)).Append("end").ToList();
        var edges = ids.Zip(ids.Skip(1), (a, b) => new { id = $"{a}-{b}", source = a, target = b });
        return JsonSerializer.Serialize(new { nodes, edges });
    }

    // ---------------- Shifts ----------------

    private async Task SeedShiftsAsync(Guid tenantId, string countryCode, CancellationToken ct)
    {
        var existing = await db.Set<Shift>().Where(s => s.TenantId == tenantId).Select(s => s.Code).ToListAsync(ct);
        var weekend = countryCode.ToUpperInvariant() switch
        {
            "IN" => new[] { DayOfWeek.Sunday },
            "SA" or "QA" or "KW" or "BH" or "OM" or "EG" => [DayOfWeek.Friday, DayOfWeek.Saturday],
            _ => [DayOfWeek.Saturday, DayOfWeek.Sunday]
        };
        if (!existing.Contains("GENERAL")) db.Add(Shift.Create(tenantId, "GENERAL", "General (09:00–18:00)", new(9, 0), new(18, 0), 60, 15, 15, weekend));
        if (!existing.Contains("EARLY")) db.Add(Shift.Create(tenantId, "EARLY", "Early (07:00–16:00)", new(7, 0), new(16, 0), 60, 10, 10, weekend));
        if (!existing.Contains("NIGHT")) db.Add(Shift.Create(tenantId, "NIGHT", "Night (22:00–07:00)", new(22, 0), new(7, 0), 60, 15, 15, weekend));
        if (!existing.Contains("FLEX")) db.Add(Shift.Create(tenantId, "FLEX", "Flexible (core 10:00–15:00)", new(8, 0), new(17, 0), 60, 0, 0, weekend, true, new(10, 0), new(15, 0)));
        if (!await db.Set<OvertimeRule>().AnyAsync(r => r.TenantId == tenantId, ct))
            db.Add(OvertimeRule.Create(tenantId, "Default overtime", 30, 1.25m, 1.5m, 2.0m, 240, 3600, requiresApproval: true));
    }

    // ---------------- Leave ----------------

    private sealed record LeaveSeed(string Code, string En, string Ar, bool Paid, string Color, decimal Entitlement, AccrualFrequency Accrual,
        bool HalfDay = true, bool Tracked = true, bool Probation = false, int Notice = 0, int? AttachmentAfter = null, Gender? Gender = null,
        decimal CarryForward = 0, int CarryExpiryMonths = 0, bool Encash = false, bool EncashOnExit = false, int MinServiceMonths = 0, int? MaxTimes = null,
        int? MaxConsecutive = null, bool CountWeekends = false, Dictionary<int, decimal>? Tiers = null);

    private async Task SeedCommonLeaveTypesAsync(Guid tenantId, CancellationToken ct) =>
        await AddLeaveTypesAsync(tenantId, null,
        [
            new("UNPAID", "Unpaid leave", "إجازة بدون راتب", false, "#94A3B8", 0, AccrualFrequency.None, Tracked: false, Probation: true, Notice: 7),
            new("COMPOFF", "Compensatory off", "إجازة تعويضية", true, "#14B8A6", 0, AccrualFrequency.None, Probation: true),
        ], ct);

    private Task SeedCountryLeaveAsync(Guid tenantId, string country, CancellationToken ct) => country switch
    {
        // UAE Federal Decree-Law 33/2021.
        "AE" => AddLeaveTypesAsync(tenantId, "AE",
        [
            new("AL_AE", "Annual leave (UAE)", "الإجازة السنوية", true, "#3B82F6", 30, AccrualFrequency.Monthly, Notice: 14, CarryForward: 15, CarryExpiryMonths: 3,
                Encash: true, EncashOnExit: true, MinServiceMonths: 6, CountWeekends: true),
            new("SL_AE", "Sick leave (UAE)", "الإجازة المرضية", true, "#EF4444", 90, AccrualFrequency.AnnualUpfront, AttachmentAfter: 2, MinServiceMonths: 3),
            new("ML_AE", "Maternity leave (UAE)", "إجازة الأمومة", true, "#EC4899", 60, AccrualFrequency.None, HalfDay: false, Tracked: false, Probation: true,
                Gender: Gender.Female, AttachmentAfter: 0, CountWeekends: true),
            new("PL_AE", "Parental leave (UAE)", "إجازة الوالدية", true, "#8B5CF6", 5, AccrualFrequency.AnnualUpfront, HalfDay: false, Probation: true),
            new("BL_AE", "Bereavement leave (UAE)", "إجازة الحداد", true, "#475569", 5, AccrualFrequency.None, HalfDay: false, Tracked: false, Probation: true),
            new("HAJJ_AE", "Hajj leave", "إجازة الحج", false, "#059669", 30, AccrualFrequency.None, HalfDay: false, Tracked: false, MaxTimes: 1, Notice: 30, CountWeekends: true),
            new("STUDY_AE", "Study leave", "إجازة الدراسة", true, "#F59E0B", 10, AccrualFrequency.AnnualUpfront, MinServiceMonths: 24, AttachmentAfter: 0),
        ], ct),
        // India: typical Shops & Establishments / Maternity Benefit Act entitlements.
        "IN" => AddLeaveTypesAsync(tenantId, "IN",
        [
            new("EL_IN", "Earned leave (India)", "الإجازة المكتسبة", true, "#3B82F6", 18, AccrualFrequency.Monthly, Notice: 7, CarryForward: 30, CarryExpiryMonths: 0,
                Encash: true, EncashOnExit: true),
            new("CL_IN", "Casual leave (India)", "الإجازة العارضة", true, "#06B6D4", 12, AccrualFrequency.AnnualUpfront, Probation: true, MaxConsecutive: 3),
            new("SL_IN", "Sick leave (India)", "الإجازة المرضية", true, "#EF4444", 12, AccrualFrequency.AnnualUpfront, Probation: true, AttachmentAfter: 2),
            new("ML_IN", "Maternity leave (India)", "إجازة الأمومة", true, "#EC4899", 182, AccrualFrequency.None, HalfDay: false, Tracked: false, Gender: Gender.Female,
                AttachmentAfter: 0, CountWeekends: true),
            new("PL_IN", "Paternity leave (India)", "إجازة الأبوة", true, "#8B5CF6", 5, AccrualFrequency.AnnualUpfront, HalfDay: false, Gender: Gender.Male),
        ], ct),
        // Saudi Labour Law (arts. 109, 113, 117, 151, 160): 21 days, 30 after five years; Hajj once after two years.
        "SA" => AddLeaveTypesAsync(tenantId, "SA",
        [
            new("AL_SA", "Annual leave (Saudi Arabia)", "الإجازة السنوية (السعودية)", true, "#3B82F6", 21, AccrualFrequency.Monthly, Notice: 14, CarryForward: 10,
                CarryExpiryMonths: 6, EncashOnExit: true, CountWeekends: true, Tiers: new() { [5] = 30 }),
            new("SL_SA", "Sick leave – full pay (Saudi Arabia)", "الإجازة المرضية بأجر كامل (السعودية)", true, "#EF4444", 30, AccrualFrequency.AnnualUpfront,
                AttachmentAfter: 1, Probation: true),
            new("ML_SA", "Maternity leave (Saudi Arabia)", "إجازة الأمومة (السعودية)", true, "#EC4899", 84, AccrualFrequency.None, HalfDay: false, Tracked: false,
                Probation: true, Gender: Gender.Female, AttachmentAfter: 0, CountWeekends: true),
            new("PL_SA", "Paternity leave (Saudi Arabia)", "إجازة الأبوة (السعودية)", true, "#8B5CF6", 3, AccrualFrequency.AnnualUpfront, HalfDay: false,
                Probation: true, Gender: Gender.Male),
            new("MAR_SA", "Marriage leave (Saudi Arabia)", "إجازة الزواج (السعودية)", true, "#F472B6", 5, AccrualFrequency.None, HalfDay: false, Tracked: false,
                Probation: true, MaxTimes: 1),
            new("BL_SA", "Bereavement leave (Saudi Arabia)", "إجازة الحداد (السعودية)", true, "#475569", 5, AccrualFrequency.None, HalfDay: false, Tracked: false,
                Probation: true),
            new("HAJJ_SA", "Hajj leave (Saudi Arabia)", "إجازة الحج (السعودية)", true, "#059669", 10, AccrualFrequency.None, HalfDay: false, Tracked: false,
                MaxTimes: 1, Notice: 30, CountWeekends: true, MinServiceMonths: 24),
        ], ct),
        // United Kingdom: 25 days plus bank holidays (above the 5.6-week statutory minimum); untaken leave is paid on exit.
        "GB" => AddLeaveTypesAsync(tenantId, "GB",
        [
            new("AL_GB", "Annual leave (UK)", "الإجازة السنوية (المملكة المتحدة)", true, "#3B82F6", 25, AccrualFrequency.Monthly, Notice: 14, CarryForward: 5,
                CarryExpiryMonths: 3, EncashOnExit: true),
            new("SL_GB", "Company sick leave (UK)", "الإجازة المرضية (المملكة المتحدة)", true, "#EF4444", 10, AccrualFrequency.AnnualUpfront, AttachmentAfter: 7,
                Probation: true),
            new("ML_GB", "Maternity leave (UK)", "إجازة الأمومة (المملكة المتحدة)", true, "#EC4899", 365, AccrualFrequency.None, HalfDay: false, Tracked: false,
                Probation: true, Gender: Gender.Female, AttachmentAfter: 0, CountWeekends: true, Notice: 105),
            new("PL_GB", "Paternity leave (UK)", "إجازة الأبوة (المملكة المتحدة)", true, "#8B5CF6", 10, AccrualFrequency.AnnualUpfront, HalfDay: false,
                Gender: Gender.Male, Notice: 105, MinServiceMonths: 6),
            new("CL_GB", "Compassionate leave (UK)", "إجازة الحداد (المملكة المتحدة)", true, "#475569", 5, AccrualFrequency.None, HalfDay: false, Tracked: false,
                Probation: true),
        ], ct),
        // Singapore Employment Act: 7 days rising by one per year of service to 14; 14 days outpatient within 60 days hospitalisation.
        "SG" => AddLeaveTypesAsync(tenantId, "SG",
        [
            new("AL_SG", "Annual leave (Singapore)", "الإجازة السنوية (سنغافورة)", true, "#3B82F6", 7, AccrualFrequency.Monthly, Notice: 7, CarryForward: 7,
                CarryExpiryMonths: 12, EncashOnExit: true, MinServiceMonths: 3,
                Tiers: new() { [1] = 8, [2] = 9, [3] = 10, [4] = 11, [5] = 12, [6] = 13, [7] = 14 }),
            new("SL_SG", "Outpatient sick leave (Singapore)", "الإجازة المرضية (سنغافورة)", true, "#EF4444", 14, AccrualFrequency.AnnualUpfront, AttachmentAfter: 1,
                MinServiceMonths: 3),
            new("HL_SG", "Hospitalisation leave (Singapore)", "إجازة الاستشفاء (سنغافورة)", true, "#DC2626", 46, AccrualFrequency.AnnualUpfront, AttachmentAfter: 0,
                MinServiceMonths: 3, CountWeekends: true),
            new("ML_SG", "Maternity leave (Singapore)", "إجازة الأمومة (سنغافورة)", true, "#EC4899", 112, AccrualFrequency.None, HalfDay: false, Tracked: false,
                Gender: Gender.Female, AttachmentAfter: 0, CountWeekends: true),
            new("PL_SG", "Paternity leave (Singapore)", "إجازة الأبوة (سنغافورة)", true, "#8B5CF6", 20, AccrualFrequency.AnnualUpfront, HalfDay: false,
                Gender: Gender.Male),
            new("CCL_SG", "Childcare leave (Singapore)", "إجازة رعاية الأطفال (سنغافورة)", true, "#F59E0B", 6, AccrualFrequency.AnnualUpfront, MinServiceMonths: 3),
        ], ct),
        // United States: no federal paid-leave entitlement; typical company PTO, state-law sick leave and unpaid FMLA leave.
        "US" => AddLeaveTypesAsync(tenantId, "US",
        [
            new("PTO_US", "Paid time off (US)", "إجازة مدفوعة (الولايات المتحدة)", true, "#3B82F6", 15, AccrualFrequency.Monthly, Notice: 14, CarryForward: 5,
                CarryExpiryMonths: 3, Tiers: new() { [5] = 20 }),
            new("SL_US", "Sick leave (US)", "الإجازة المرضية (الولايات المتحدة)", true, "#EF4444", 5, AccrualFrequency.AnnualUpfront, Probation: true),
            new("FMLA_US", "Family and medical leave (FMLA, unpaid)", "إجازة عائلية وطبية غير مدفوعة", false, "#94A3B8", 60, AccrualFrequency.None, HalfDay: false,
                Tracked: false, AttachmentAfter: 0, MinServiceMonths: 12, Notice: 30),
            new("PAR_US", "Parental leave (US)", "إجازة الوالدية (الولايات المتحدة)", true, "#8B5CF6", 20, AccrualFrequency.None, HalfDay: false, Tracked: false),
            new("BL_US", "Bereavement leave (US)", "إجازة الحداد (الولايات المتحدة)", true, "#475569", 3, AccrualFrequency.None, HalfDay: false, Tracked: false,
                Probation: true),
        ], ct),
        _ => AddLeaveTypesAsync(tenantId, country,
        [
            new($"AL_{country}", $"Annual leave ({country})", "الإجازة السنوية", true, "#3B82F6", 21, AccrualFrequency.Monthly, Notice: 7, CarryForward: 5, CarryExpiryMonths: 3),
            new($"SL_{country}", $"Sick leave ({country})", "الإجازة المرضية", true, "#EF4444", 10, AccrualFrequency.AnnualUpfront, AttachmentAfter: 2),
        ], ct)
    };

    private async Task AddLeaveTypesAsync(Guid tenantId, string? country, LeaveSeed[] seeds, CancellationToken ct)
    {
        var existing = await db.Set<LeaveType>().Where(t => t.TenantId == tenantId).Select(t => t.Code).ToListAsync(ct);
        var from = new DateOnly(DateTime.UtcNow.Year, 1, 1);
        foreach (var s in seeds.Where(s => !existing.Contains(s.Code)))
        {
            var type = LeaveType.Create(tenantId, s.Code, L(s.En, s.Ar), s.Paid, s.Color, country);
            type.Configure(s.HalfDay, allowNegative: false, maxNegative: 0, s.MaxConsecutive, s.Notice, s.AttachmentAfter, s.CountWeekends, countHolidays: false,
                allowOverlap: false, maxTeamAbsencePercent: null, s.Tracked, s.Probation, s.MaxTimes, s.Gender, null);
            db.Add(type);
            if (!s.Tracked || s.Accrual == AccrualFrequency.None && s.Entitlement == 0) continue;
            var policy = LeavePolicy.Create(tenantId, type.Id, $"{s.En} – standard", s.Accrual, s.Entitlement, from);
            policy.Configure(proRataJoin: true, proRataExit: true, s.MinServiceMonths, s.CarryForward, s.CarryExpiryMonths, maxBalance: null, s.Encash,
                maxEncashmentDays: s.Encash ? 30 : 0, s.EncashOnExit, roundingStep: 0.5m, serviceTiers: s.Tiers, employmentType: null);
            db.Add(policy);
        }
    }

    // ---------------- Holidays ----------------

    private async Task SeedHolidaysAsync(Guid tenantId, string country, CancellationToken ct)
    {
        if (await db.Set<HolidayCalendar>().AnyAsync(c => c.TenantId == tenantId && c.CountryCode == country, ct)) return;
        var list = HolidayData.For(country);
        if (list.Count == 0) return;
        var cal = HolidayCalendar.Create(tenantId, $"{country} public holidays", country, isDefault: true);
        foreach (var h in list) cal.AddHoliday(h.Date, L(h.En, h.Ar), h.Optional);
        db.Add(cal);
    }

    // ---------------- Pay components ----------------

    private async Task SeedPayComponentsAsync(Guid tenantId, string country, CancellationToken ct)
    {
        var existing = await db.Set<PayComponent>().Where(c => c.TenantId == tenantId).Select(c => c.Code).ToListAsync(ct);
        void Add(string code, string en, string ar, PayComponentType type, CalculationMethod method, int order, bool taxable = true, bool prorated = true,
            bool gratuity = false, bool social = false, string? formula = null, string? baseComponent = null, decimal? pct = null, string? countryCode = null, bool system = false)
        {
            if (existing.Contains(code)) return;
            existing.Add(code);
            var c = PayComponent.Create(tenantId, code, L(en, ar), type, method, formula, baseComponent, pct, order, order, system);
            c.Configure(taxable, recurring: method != CalculationMethod.Input, prorated, gratuity, social, showOnPayslip: true, RoundingRule.Nearest, 2, null, countryCode);
            db.Add(c);
        }

        Add("BASIC", "Basic salary", "الراتب الأساسي", PayComponentType.Earning, CalculationMethod.Fixed, 10, gratuity: true, social: true, system: true);
        Add("OT", "Overtime", "العمل الإضافي", PayComponentType.Earning, CalculationMethod.Formula, 60, prorated: false,
            formula: OvertimeFormula);
        Add("SHIFT_ALLOW", "Shift allowance", "بدل المناوبة", PayComponentType.Earning, CalculationMethod.Formula, 62, prorated: false, formula: "SHIFT_ALLOWANCE");
        Add("BONUS", "Bonus", "مكافأة", PayComponentType.Earning, CalculationMethod.Input, 70, prorated: false);
        Add("ADV_REC", "Advance recovery", "استرداد سلفة", PayComponentType.Deduction, CalculationMethod.Input, 910, taxable: false, prorated: false);
        switch (country)
        {
            case "AE":
                Add("HOUSING", "Housing allowance", "بدل السكن", PayComponentType.Earning, CalculationMethod.Fixed, 20, social: true, countryCode: "AE");
                Add("TRANSPORT", "Transport allowance", "بدل المواصلات", PayComponentType.Earning, CalculationMethod.Fixed, 30, countryCode: "AE");
                Add("OTHER_ALW", "Other allowance", "بدلات أخرى", PayComponentType.Earning, CalculationMethod.Fixed, 40, countryCode: "AE");
                Add("TICKET", "Air ticket allowance", "بدل تذاكر السفر", PayComponentType.Earning, CalculationMethod.Input, 75, prorated: false, countryCode: "AE");
                break;
            case "IN":
                Add("HRA", "House rent allowance", "بدل إيجار السكن", PayComponentType.Earning, CalculationMethod.PercentOfComponent, 20, baseComponent: "BASIC", pct: 40, countryCode: "IN");
                Add("CONVEYANCE", "Conveyance allowance", "بدل التنقل", PayComponentType.Earning, CalculationMethod.Fixed, 30, countryCode: "IN");
                Add("SPECIAL", "Special allowance", "بدل خاص", PayComponentType.Earning, CalculationMethod.Fixed, 40, countryCode: "IN");
                Add("LTA", "Leave travel allowance", "بدل سفر الإجازة", PayComponentType.Earning, CalculationMethod.Input, 75, prorated: false, countryCode: "IN");
                break;
            case "SA":
                // Basic + housing form the GOSI contribution wage and the end-of-service wage.
                Add("HOUSING_SA", "Housing allowance", "بدل السكن", PayComponentType.Earning, CalculationMethod.Fixed, 20, gratuity: true, social: true, countryCode: "SA");
                Add("TRANSPORT_SA", "Transport allowance", "بدل المواصلات", PayComponentType.Earning, CalculationMethod.Fixed, 30, countryCode: "SA");
                Add("OTHER_ALW_SA", "Other allowance", "بدلات أخرى", PayComponentType.Earning, CalculationMethod.Fixed, 40, countryCode: "SA");
                break;
            case "GB":
                Add("CAR_ALW_GB", "Car allowance", "بدل السيارة", PayComponentType.Earning, CalculationMethod.Fixed, 30, countryCode: "GB");
                Add("LONDON_GB", "London weighting", "بدل لندن", PayComponentType.Earning, CalculationMethod.Fixed, 35, countryCode: "GB");
                break;
            case "SG":
                Add("FIXED_ALW_SG", "Fixed allowance", "بدل ثابت", PayComponentType.Earning, CalculationMethod.Fixed, 30, countryCode: "SG");
                Add("AWS_SG", "Annual wage supplement (13th month)", "الراتب الإضافي السنوي", PayComponentType.Earning, CalculationMethod.Input, 75, prorated: false, countryCode: "SG");
                break;
            case "US":
                Add("STIPEND_US", "Remote work stipend", "بدل العمل عن بعد", PayComponentType.Earning, CalculationMethod.Fixed, 30, countryCode: "US");
                break;
        }
    }
}

/// <summary>Public holidays. Islamic holidays depend on moon sighting; dates are the expected Gregorian dates and should be confirmed each year.</summary>
internal static class HolidayData
{
    public sealed record H(DateOnly Date, string En, string Ar, bool Optional = false);
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    public static IReadOnlyList<H> For(string country) => country switch
    {
        "AE" =>
        [
            new(D(2026, 1, 1), "New Year's Day", "رأس السنة الميلادية"),
            new(D(2026, 3, 19), "Eid al-Fitr holiday", "عطلة عيد الفطر"), new(D(2026, 3, 20), "Eid al-Fitr", "عيد الفطر"), new(D(2026, 3, 21), "Eid al-Fitr holiday", "عطلة عيد الفطر"),
            new(D(2026, 5, 26), "Arafat Day", "يوم عرفة"), new(D(2026, 5, 27), "Eid al-Adha", "عيد الأضحى"), new(D(2026, 5, 28), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2026, 5, 29), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2026, 6, 16), "Islamic New Year", "رأس السنة الهجرية"),
            new(D(2026, 8, 25), "Prophet Muhammad's Birthday", "المولد النبوي الشريف"),
            new(D(2026, 12, 1), "Commemoration Day", "يوم الشهيد"), new(D(2026, 12, 2), "National Day", "اليوم الوطني"), new(D(2026, 12, 3), "National Day holiday", "عطلة اليوم الوطني"),
            new(D(2027, 1, 1), "New Year's Day", "رأس السنة الميلادية"),
            new(D(2027, 3, 9), "Eid al-Fitr holiday", "عطلة عيد الفطر"), new(D(2027, 3, 10), "Eid al-Fitr", "عيد الفطر"), new(D(2027, 3, 11), "Eid al-Fitr holiday", "عطلة عيد الفطر"),
            new(D(2027, 5, 15), "Arafat Day", "يوم عرفة"), new(D(2027, 5, 16), "Eid al-Adha", "عيد الأضحى"), new(D(2027, 5, 17), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2027, 5, 18), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2027, 6, 6), "Islamic New Year", "رأس السنة الهجرية"),
            new(D(2027, 8, 14), "Prophet Muhammad's Birthday", "المولد النبوي الشريف"),
            new(D(2027, 12, 1), "Commemoration Day", "يوم الشهيد"), new(D(2027, 12, 2), "National Day", "اليوم الوطني"), new(D(2027, 12, 3), "National Day holiday", "عطلة اليوم الوطني"),
        ],
        "IN" =>
        [
            new(D(2026, 1, 26), "Republic Day", "يوم الجمهورية"),
            new(D(2026, 3, 4), "Holi", "عيد هولي"),
            new(D(2026, 3, 20), "Id-ul-Fitr", "عيد الفطر", true),
            new(D(2026, 4, 3), "Good Friday", "الجمعة العظيمة", true),
            new(D(2026, 5, 1), "Labour Day", "عيد العمال", true),
            new(D(2026, 8, 15), "Independence Day", "يوم الاستقلال"),
            new(D(2026, 10, 2), "Gandhi Jayanti", "ذكرى ميلاد غاندي"),
            new(D(2026, 10, 20), "Dussehra", "عيد دوسهرا"),
            new(D(2026, 11, 8), "Diwali", "عيد ديوالي"),
            new(D(2026, 12, 25), "Christmas Day", "عيد الميلاد", true),
            new(D(2027, 1, 26), "Republic Day", "يوم الجمهورية"),
            new(D(2027, 3, 10), "Id-ul-Fitr", "عيد الفطر", true),
            new(D(2027, 3, 22), "Holi", "عيد هولي"),
            new(D(2027, 3, 26), "Good Friday", "الجمعة العظيمة", true),
            new(D(2027, 5, 1), "Labour Day", "عيد العمال", true),
            new(D(2027, 8, 15), "Independence Day", "يوم الاستقلال"),
            new(D(2027, 10, 2), "Gandhi Jayanti", "ذكرى ميلاد غاندي"),
            new(D(2027, 10, 9), "Dussehra", "عيد دوسهرا"),
            new(D(2027, 10, 29), "Diwali", "عيد ديوالي"),
            new(D(2027, 12, 25), "Christmas Day", "عيد الميلاد", true),
        ],
        // Expected dates; Islamic holidays follow moon sighting and are confirmed by the government each year.
        "SA" =>
        [
            new(D(2026, 2, 22), "Founding Day", "يوم التأسيس"),
            new(D(2026, 3, 19), "Eid al-Fitr holiday", "عطلة عيد الفطر"), new(D(2026, 3, 20), "Eid al-Fitr", "عيد الفطر"), new(D(2026, 3, 21), "Eid al-Fitr holiday", "عطلة عيد الفطر"),
            new(D(2026, 3, 22), "Eid al-Fitr holiday", "عطلة عيد الفطر"),
            new(D(2026, 5, 26), "Arafat Day", "يوم عرفة"), new(D(2026, 5, 27), "Eid al-Adha", "عيد الأضحى"), new(D(2026, 5, 28), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2026, 5, 29), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2026, 9, 23), "Saudi National Day", "اليوم الوطني السعودي"),
            new(D(2027, 2, 22), "Founding Day", "يوم التأسيس"),
            new(D(2027, 3, 9), "Eid al-Fitr holiday", "عطلة عيد الفطر"), new(D(2027, 3, 10), "Eid al-Fitr", "عيد الفطر"), new(D(2027, 3, 11), "Eid al-Fitr holiday", "عطلة عيد الفطر"),
            new(D(2027, 3, 12), "Eid al-Fitr holiday", "عطلة عيد الفطر"),
            new(D(2027, 5, 15), "Arafat Day", "يوم عرفة"), new(D(2027, 5, 16), "Eid al-Adha", "عيد الأضحى"), new(D(2027, 5, 17), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2027, 5, 18), "Eid al-Adha holiday", "عطلة عيد الأضحى"),
            new(D(2027, 9, 23), "Saudi National Day", "اليوم الوطني السعودي"),
        ],
        // England and Wales bank holidays, with weekend substitute days.
        "GB" =>
        [
            new(D(2026, 1, 1), "New Year's Day", "رأس السنة الميلادية"), new(D(2026, 4, 3), "Good Friday", "الجمعة العظيمة"),
            new(D(2026, 4, 6), "Easter Monday", "اثنين الفصح"), new(D(2026, 5, 4), "Early May bank holiday", "عطلة بداية مايو"),
            new(D(2026, 5, 25), "Spring bank holiday", "عطلة الربيع"), new(D(2026, 8, 31), "Summer bank holiday", "عطلة الصيف"),
            new(D(2026, 12, 25), "Christmas Day", "عيد الميلاد"), new(D(2026, 12, 28), "Boxing Day (substitute day)", "يوم الهدايا (بديل)"),
            new(D(2027, 1, 1), "New Year's Day", "رأس السنة الميلادية"), new(D(2027, 3, 26), "Good Friday", "الجمعة العظيمة"),
            new(D(2027, 3, 29), "Easter Monday", "اثنين الفصح"), new(D(2027, 5, 3), "Early May bank holiday", "عطلة بداية مايو"),
            new(D(2027, 5, 31), "Spring bank holiday", "عطلة الربيع"), new(D(2027, 8, 30), "Summer bank holiday", "عطلة الصيف"),
            new(D(2027, 12, 27), "Christmas Day (substitute day)", "عيد الميلاد (بديل)"), new(D(2027, 12, 28), "Boxing Day (substitute day)", "يوم الهدايا (بديل)"),
        ],
        // Gazetted holidays; a holiday on a Sunday moves to Monday. Some festival dates are expected and confirmed each year.
        "SG" =>
        [
            new(D(2026, 1, 1), "New Year's Day", "رأس السنة الميلادية"),
            new(D(2026, 2, 17), "Chinese New Year", "رأس السنة الصينية"), new(D(2026, 2, 18), "Chinese New Year (day 2)", "رأس السنة الصينية (اليوم الثاني)"),
            new(D(2026, 3, 21), "Hari Raya Puasa", "عيد الفطر"), new(D(2026, 4, 3), "Good Friday", "الجمعة العظيمة"),
            new(D(2026, 5, 1), "Labour Day", "عيد العمال"), new(D(2026, 5, 27), "Hari Raya Haji", "عيد الأضحى"),
            new(D(2026, 6, 1), "Vesak Day (observed)", "يوم فيساك"), new(D(2026, 8, 10), "National Day (observed)", "اليوم الوطني"),
            new(D(2026, 11, 9), "Deepavali (observed)", "ديوالي"), new(D(2026, 12, 25), "Christmas Day", "عيد الميلاد"),
            new(D(2027, 1, 1), "New Year's Day", "رأس السنة الميلادية"),
            new(D(2027, 2, 8), "Chinese New Year (observed)", "رأس السنة الصينية"), new(D(2027, 2, 9), "Chinese New Year (day 2, observed)", "رأس السنة الصينية (اليوم الثاني)"),
            new(D(2027, 3, 10), "Hari Raya Puasa", "عيد الفطر"), new(D(2027, 3, 26), "Good Friday", "الجمعة العظيمة"),
            new(D(2027, 5, 17), "Hari Raya Haji (observed)", "عيد الأضحى"), new(D(2027, 5, 20), "Vesak Day", "يوم فيساك"),
            new(D(2027, 8, 9), "National Day", "اليوم الوطني"), new(D(2027, 10, 28), "Deepavali", "ديوالي"),
            new(D(2027, 12, 25), "Christmas Day", "عيد الميلاد"),
        ],
        // Federal holidays, observed on the nearest weekday.
        "US" =>
        [
            new(D(2026, 1, 1), "New Year's Day", "رأس السنة الميلادية"), new(D(2026, 1, 19), "Martin Luther King Jr. Day", "يوم مارتن لوثر كينغ"),
            new(D(2026, 2, 16), "Presidents' Day", "يوم الرؤساء"), new(D(2026, 5, 25), "Memorial Day", "يوم الذكرى"),
            new(D(2026, 6, 19), "Juneteenth", "يوم التحرر"), new(D(2026, 7, 3), "Independence Day (observed)", "يوم الاستقلال"),
            new(D(2026, 9, 7), "Labor Day", "عيد العمال"), new(D(2026, 10, 12), "Columbus Day", "يوم كولومبوس", true),
            new(D(2026, 11, 11), "Veterans Day", "يوم المحاربين القدامى", true), new(D(2026, 11, 26), "Thanksgiving Day", "عيد الشكر"),
            new(D(2026, 12, 25), "Christmas Day", "عيد الميلاد"),
            new(D(2027, 1, 1), "New Year's Day", "رأس السنة الميلادية"), new(D(2027, 1, 18), "Martin Luther King Jr. Day", "يوم مارتن لوثر كينغ"),
            new(D(2027, 2, 15), "Presidents' Day", "يوم الرؤساء"), new(D(2027, 5, 31), "Memorial Day", "يوم الذكرى"),
            new(D(2027, 6, 18), "Juneteenth (observed)", "يوم التحرر"), new(D(2027, 7, 5), "Independence Day (observed)", "يوم الاستقلال"),
            new(D(2027, 9, 6), "Labor Day", "عيد العمال"), new(D(2027, 10, 11), "Columbus Day", "يوم كولومبوس", true),
            new(D(2027, 11, 11), "Veterans Day", "يوم المحاربين القدامى", true), new(D(2027, 11, 25), "Thanksgiving Day", "عيد الشكر"),
            new(D(2027, 12, 24), "Christmas Day (observed)", "عيد الميلاد"),
        ],
        _ => []
    };
}
