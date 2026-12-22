using System.Text.Json.Nodes;
using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Features.Reporting;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Dashboards;
using HCM.Domain.Organization;
using HCM.Domain.Reporting;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Infrastructure.Messaging;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HCM.Infrastructure.Seeding;

/// <summary>
/// Idempotent seeding of platform-wide (tenant-less) reference data: plans, countries, the default menu, standard reports,
/// system dashboard templates and default notification templates. Existing rows (matched by code/key) are left untouched,
/// so tenants and platform admins can edit them safely.
/// </summary>
public sealed class PlatformSeeder(HcmDbContext db, IUnitOfWork uow, ILogger<PlatformSeeder> logger)
{
    private static LocalizedText L(string en, string ar) => LocalizedText.Of(en, ar);

    public async Task SeedAsync(CancellationToken ct)
    {
        await SeedPlansAsync(ct);
        await SeedCountriesAsync(ct);
        await SeedMenuAsync(ct);
        await SeedReportsAsync(ct);
        await SeedDashboardsAsync(ct);
        await SeedNotificationTemplatesAsync(ct);
        await SeedSettingDefinitionsAsync(ct);
        await uow.SaveChangesAsync(ct);
        logger.LogInformation("Platform reference data seeded");
    }

    // ---------------- Setting catalogue ----------------

    private static readonly Dictionary<string, (string En, string Ar, string? Module, SettingScope Highest)> SettingMeta = new()
    {
        ["security.policy"] = ("Security policy", "سياسة الأمان", null, SettingScope.Tenant),
        ["leave.general"] = ("Leave", "الإجازات", Modules.Leave, SettingScope.Employee),
        ["attendance.general"] = ("Attendance", "الحضور", Modules.Attendance, SettingScope.Employee),
        ["attendance.roster"] = ("Roster planning", "تخطيط المناوبات", Modules.Attendance, SettingScope.Department),
        ["payroll.general"] = ("Payroll", "الرواتب", Modules.Payroll, SettingScope.LegalEntity),
        ["assets.general"] = ("Assets", "الأصول", Modules.Assets, SettingScope.LegalEntity),
        ["employees.general"] = ("Employees", "الموظفون", Modules.Employees, SettingScope.LegalEntity),
        ["localization.general"] = ("Language and formats", "اللغة والتنسيقات", null, SettingScope.Employee),
        ["notifications.general"] = ("Notifications", "الإشعارات", null, SettingScope.Employee),
        ["features.toggles"] = ("Feature toggles", "تفعيل الميزات", null, SettingScope.Tenant),
        ["privacy.retention"] = ("Data retention", "الاحتفاظ بالبيانات", null, SettingScope.Tenant),
    };

    /// <summary>
    /// One catalogue entry per typed settings class ([SettingKey]). The default value follows the code, so a new option shows up in
    /// Administration → Settings on the next start; labels and scopes set by a platform admin are kept.
    /// </summary>
    private async Task SeedSettingDefinitionsAsync(CancellationToken ct)
    {
        var existing = await db.Set<SettingDefinition>().IgnoreQueryFilters().ToDictionaryAsync(d => d.Key, ct);
        var types = typeof(HCM.Application.Common.Settings.SettingKeyAttribute).Assembly.GetTypes()
            .Select(t => (Type: t, Attr: (HCM.Application.Common.Settings.SettingKeyAttribute?)Attribute.GetCustomAttribute(t, typeof(HCM.Application.Common.Settings.SettingKeyAttribute))))
            .Where(x => x.Attr is not null && x.Type.GetConstructor(Type.EmptyTypes) is not null);
        foreach (var (type, attr) in types)
        {
            var key = attr!.Key;
            var defaults = JsonSerializer.Serialize(Activator.CreateInstance(type), type, HCM.Application.Common.Settings.SettingsResolver.Json);
            var meta = SettingMeta.TryGetValue(key, out var m) ? m : (key, key, null, SettingScope.Employee);
            if (existing.TryGetValue(key, out var def))
            {
                if (def.DefaultValueJson != defaults) def.Update(def.Label, def.JsonSchema, defaults, def.LowestScope, def.HighestScope);
                continue;
            }
            db.Add(SettingDefinition.Create(key, key.Split('.')[0], L(meta.En, meta.Ar), "{}", defaults, SettingScope.Tenant, meta.Highest, meta.Module));
        }
    }

    // ---------------- Plans ----------------

    private async Task SeedPlansAsync(CancellationToken ct)
    {
        var existing = await db.Set<Plan>().IgnoreQueryFilters().Select(p => p.Code).ToListAsync(ct);
        string[] core = [Modules.Core, Modules.Ess, Modules.Employees, Modules.Leave, Modules.Workflow, Modules.Dashboards];
        var plans = new[]
        {
            (Plan.Create("free", "Free", PlanTier.Free, 10, 12, 1, 0, core, ["standard-reports"], 0, "For very small teams getting started."), 0m, 0m, 0m, 0m, 0m, 0m),
            (Plan.Create("basic", "Basic", PlanTier.Basic, 100, 120, 10, 14, [.. core, Modules.Attendance, Modules.Reports], ["standard-reports", "custom-reports"], 1,
                "Core HR, leave and attendance."), 4m, 40m, 15m, 150m, 300m, 3000m),
            (Plan.Create("pro", "Pro", PlanTier.Pro, 1000, 1200, 100, 14, [.. core, Modules.Attendance, Modules.Reports, Modules.Payroll, Modules.Assets, Modules.Api],
                ["standard-reports", "custom-reports", "webhooks", "api-access", "scheduled-reports"], 2, "Full HCM with payroll and assets."), 8m, 80m, 30m, 300m, 600m, 6000m),
            (Plan.Create("enterprise", "Enterprise", PlanTier.Enterprise, 100_000, 120_000, 2000, 30,
                [.. core, Modules.Attendance, Modules.Reports, Modules.Payroll, Modules.Assets, Modules.Api, Modules.Sso],
                ["standard-reports", "custom-reports", "webhooks", "api-access", "scheduled-reports", "sso", "white-label", "dedicated-database"], 3,
                "Unlimited scale, SSO, white-label and dedicated database."), 12m, 120m, 45m, 450m, 900m, 9000m),
        };
        foreach (var (plan, usdM, usdA, aedM, aedA, inrM, inrA) in plans)
        {
            if (existing.Contains(plan.Code)) continue;
            plan.SetPrice("USD", usdM, usdA);
            plan.SetPrice("AED", aedM, aedA);
            plan.SetPrice("INR", inrM, inrA);
            db.Add(plan);
        }
    }

    // ---------------- Countries ----------------

    // Default statutory parameters, editable per country in Administration → Countries. Keys are read by the country payroll rules.
    // Annuity rates (SA) and pension rates and salary limits (AE) are left out: the rules pick them by the employee's registration date.
    private const string SaudiStatutory =
        """{"sanedEmployeeRate":0.0075,"sanedEmployerRate":0.0075,"hazardsEmployerRate":0.02,"wageFloor":1500,"wageCeiling":45000,"gosiNationalities":["SA"]}""";
    private const string UaeStatutory = """{"pensionNationalities":["AE"],"sector":"private","wpsEnabled":true}""";

    // Earlier shipped defaults that pinned those rates; a country still holding one of them unedited is moved to the current defaults.
    private static readonly Dictionary<string, (string Old, string New)> RetiredStatutoryDefaults = new()
    {
        ["SA"] = ("""{"annuityEmployeeRate":0.09,"annuityEmployerRate":0.09,"sanedEmployeeRate":0.0075,"sanedEmployerRate":0.0075,"hazardsEmployerRate":0.02,"wageFloor":1500,"wageCeiling":45000,"gosiNationalities":["SA"]}""", SaudiStatutory),
        ["AE"] = ("""{"employeePensionRate":0.11,"employerPensionRate":0.15,"pensionSalaryCap":50000,"pensionSalaryFloor":3000,"pensionNationalities":["AE"],"wpsEnabled":true}""", UaeStatutory)
    };
    private const string UkStatutory =
        """{"personalAllowance":12570,"taxBands":[{"upTo":37700,"rate":0.20},{"upTo":125140,"rate":0.40},{"rate":0.45}],"niPrimaryThreshold":12570,"niUpperEarningsLimit":50270,"niSecondaryThreshold":5000,"niMainRate":0.08,"niUpperRate":0.02,"niEmployerRate":0.15,"pensionLowerLimit":6240,"pensionUpperLimit":50270,"pensionEmployeeRate":0.05,"pensionEmployerRate":0.03,"redundancyWeeklyPayCap":719}""";
    private const string UsStatutory =
        """{"standardDeduction":16100,"socialSecurityWageBase":184500,"socialSecurityRate":0.062,"medicareRate":0.0145,"additionalMedicareRate":0.009,"additionalMedicareThreshold":200000,"futaRate":0.006,"futaWageBase":7000,"stateTaxRates":{}}""";
    private const string SingaporeStatutory =
        """{"ordinaryWageCeiling":8000,"cpfNationalities":["SG"],"sdlRate":0.0025,"sdlMinimum":2,"sdlMaximum":11.25}""";

    private async Task SeedCountriesAsync(CancellationToken ct)
    {
        var existing = await db.Set<Country>().IgnoreQueryFilters().Select(c => c.Code).ToListAsync(ct);
        DayOfWeek[] friSat = [DayOfWeek.Friday, DayOfWeek.Saturday], satSun = [DayOfWeek.Saturday, DayOfWeek.Sunday], sun = [DayOfWeek.Sunday];
        var countries = new[]
        {
            Country.Create("AE", L("United Arab Emirates", "الإمارات العربية المتحدة"), "AED", "+971", "Asia/Dubai", "ar-AE", satSun,
                ["EmiratesId", "Passport", "Visa", "LabourCard"], "AE", UaeStatutory),
            Country.Create("IN", L("India", "الهند"), "INR", "+91", "Asia/Kolkata", "en-IN", sun, ["Aadhaar", "PAN", "Passport", "UAN"], "IN",
                """{"pfRate":0.12,"pfWageCeiling":15000,"esiEmployeeRate":0.0075,"esiEmployerRate":0.0325,"esiWageCeiling":21000,"taxRegime":"new","professionalTaxState":"KA"}"""),
            Country.Create("SA", L("Saudi Arabia", "المملكة العربية السعودية"), "SAR", "+966", "Asia/Riyadh", "ar-SA", friSat, ["Iqama", "NationalId", "Passport", "GosiNumber"], "SA", SaudiStatutory),
            Country.Create("QA", L("Qatar", "قطر"), "QAR", "+974", "Asia/Qatar", "ar-QA", friSat, ["QID", "Passport"], null),
            Country.Create("KW", L("Kuwait", "الكويت"), "KWD", "+965", "Asia/Kuwait", "ar-KW", friSat, ["CivilId", "Passport"], null),
            Country.Create("BH", L("Bahrain", "البحرين"), "BHD", "+973", "Asia/Bahrain", "ar-BH", friSat, ["CPR", "Passport"], null),
            Country.Create("OM", L("Oman", "عُمان"), "OMR", "+968", "Asia/Muscat", "ar-OM", friSat, ["ResidentCard", "Passport"], null),
            Country.Create("EG", L("Egypt", "مصر"), "EGP", "+20", "Africa/Cairo", "ar-EG", friSat, ["NationalId", "Passport"], null),
            Country.Create("GB", L("United Kingdom", "المملكة المتحدة"), "GBP", "+44", "Europe/London", "en-GB", satSun, ["NINO", "Passport", "RightToWork"], "GB", UkStatutory),
            Country.Create("US", L("United States", "الولايات المتحدة"), "USD", "+1", "America/New_York", "en-US", satSun, ["SSN", "Passport", "I9"], "US", UsStatutory, "MM/dd/yyyy"),
            Country.Create("SG", L("Singapore", "سنغافورة"), "SGD", "+65", "Asia/Singapore", "en-SG", satSun, ["NRIC", "FIN", "Passport", "WorkPass"], "SG", SingaporeStatutory),
        };
        foreach (var c in countries.Where(c => !existing.Contains(c.Code))) db.Add(c);

        // Countries seeded before their payroll rule existed get linked to it (customised statutory settings are kept).
        var rules = new Dictionary<string, string> { ["SA"] = SaudiStatutory, ["GB"] = UkStatutory, ["US"] = UsStatutory, ["SG"] = SingaporeStatutory };
        var ruleCountries = rules.Keys.ToArray();
        var stale = await db.Set<Country>().IgnoreQueryFilters().Where(c => ruleCountries.Contains(c.Code) && c.PayrollRuleCode == null).ToListAsync(ct);
        foreach (var c in stale) c.UsePayrollRule(c.Code, rules[c.Code]);

        var retiredCodes = RetiredStatutoryDefaults.Keys.ToArray();
        foreach (var c in await db.Set<Country>().IgnoreQueryFilters().Where(c => retiredCodes.Contains(c.Code)).ToListAsync(ct))
            if (JsonNode.DeepEquals(Parse(c.StatutoryRulesJson), Parse(RetiredStatutoryDefaults[c.Code].Old))) c.ReplaceStatutoryRules(RetiredStatutoryDefaults[c.Code].New);

        static JsonNode? Parse(string json) { try { return JsonNode.Parse(json); } catch (System.Text.Json.JsonException) { return null; } }
    }

    // ---------------- Menu ----------------

    internal sealed record MenuSeed(string Key, string? Parent, string En, string Ar, string Icon, string? Route, int Order, string? Permission, string? Module,
        bool Group = false, bool MobileTab = false, string? Accent = null);

    /// <summary>Default navigation. Routes match the SPA router; tenants override labels, order, icons and visibility per key.</summary>
    internal static readonly MenuSeed[] Menu =
    [
        new("home", null, "Home", "الرئيسية", "pi pi-home", "/", 0, null, null, MobileTab: true),
        new("me", null, "My space", "مساحتي", "pi pi-user", null, 10, null, Modules.Ess, Group: true, Accent: "#0EA5E9"),
        new("me.profile", "me", "My profile", "ملفي الشخصي", "pi pi-id-card", "/me/profile", 1, Permissions.Ess.ProfileView, Modules.Ess, MobileTab: true),
        new("me.leave", "me", "My leave", "إجازاتي", "pi pi-calendar", "/me/leave", 2, Permissions.Leave.RequestCreate, Modules.Leave, MobileTab: true),
        new("me.attendance", "me", "My attendance", "حضوري", "pi pi-clock", "/me/attendance", 3, Permissions.Attendance.Punch, Modules.Attendance, MobileTab: true),
        new("me.payslips", "me", "My payslips", "قسائم راتبي", "pi pi-wallet", "/me/payslips", 4, Permissions.Ess.PayslipView, Modules.Payroll),
        new("me.tax", "me", "My tax", "ضرائبي", "pi pi-percentage", "/me/tax", 9, Permissions.Ess.PayslipView, Modules.Payroll),
        new("me.requests", "me", "My requests", "طلباتي", "pi pi-inbox", "/me/requests", 5, Permissions.Ess.RequestCreate, Modules.Ess),
        new("me.assets", "me", "My assets", "عُهدتي", "pi pi-box", "/me/assets", 6, Permissions.Assets.RequestCreate, Modules.Assets),
        new("me.documents", "me", "My documents", "مستنداتي", "pi pi-folder", "/me/documents", 7, Permissions.Ess.DocumentView, Modules.Ess),
        new("me.privacy", "me", "Privacy", "الخصوصية", "pi pi-shield", "/me/privacy", 8, Permissions.Ess.ProfileView, Modules.Ess),
        new("me.roster", "me", "My roster", "جدول مناوباتي", "pi pi-calendar-clock", "/me/roster", 3, Permissions.Attendance.Punch, Modules.Attendance),
        new("approvals", null, "Approvals", "الموافقات", "pi pi-check-square", "/approvals", 20, null, Modules.Workflow, MobileTab: true),

        new("people", null, "People", "الموظفون", "pi pi-users", null, 30, Permissions.Employees.View, Modules.Employees, Group: true, Accent: "#6366F1"),
        new("people.directory", "people", "Employees", "الموظفون", "pi pi-users", "/employees", 1, Permissions.Employees.View, Modules.Employees),
        new("people.changes", "people", "Change requests", "طلبات التعديل", "pi pi-pencil", "/employees/changes", 2, Permissions.Employees.ChangeApprove, Modules.Employees),
        new("people.org", "people", "Organization", "الهيكل التنظيمي", "pi pi-sitemap", "/organization", 3, Permissions.Organization.View, Modules.Employees),
        new("people.import", "people", "Import", "استيراد", "pi pi-upload", "/employees/import", 4, Permissions.Employees.Import, Modules.Employees),
        new("people.fte", "people", "FTE by company", "المكافئ بدوام كامل حسب الشركة", "pi pi-chart-bar", "/employees/fte-by-company", 5, Permissions.Employees.View, Modules.Employees),

        new("leave", null, "Leave", "الإجازات", "pi pi-calendar", null, 40, Permissions.Leave.RequestView, Modules.Leave, Group: true, Accent: "#10B981"),
        new("leave.requests", "leave", "Leave requests", "طلبات الإجازة", "pi pi-list", "/leave/requests", 1, Permissions.Leave.RequestView, Modules.Leave),
        new("leave.calendar", "leave", "Team calendar", "تقويم الفريق", "pi pi-calendar-plus", "/leave/calendar", 2, Permissions.Leave.RequestView, Modules.Leave),
        new("leave.balances", "leave", "Balances", "الأرصدة", "pi pi-chart-bar", "/leave/balances", 3, Permissions.Leave.BalanceView, Modules.Leave),
        new("leave.types", "leave", "Leave types & policies", "أنواع وسياسات الإجازات", "pi pi-cog", "/leave/types", 4, Permissions.Leave.TypeManage, Modules.Leave),
        new("leave.holidays", "leave", "Holidays", "العطلات الرسمية", "pi pi-sun", "/leave/holidays", 5, Permissions.Leave.HolidayManage, Modules.Leave),

        new("attendance", null, "Attendance", "الحضور", "pi pi-clock", null, 50, Permissions.Attendance.View, Modules.Attendance, Group: true, Accent: "#F59E0B"),
        new("attendance.records", "attendance", "Daily attendance", "الحضور اليومي", "pi pi-list", "/attendance/records", 1, Permissions.Attendance.View, Modules.Attendance),
        new("attendance.regularizations", "attendance", "Regularizations", "تصحيح الحضور", "pi pi-replay", "/attendance/regularizations", 2, Permissions.Attendance.RegularizeApprove, Modules.Attendance),
        new("attendance.timesheets", "attendance", "Timesheets", "الجداول الزمنية", "pi pi-table", "/attendance/timesheets", 3, Permissions.Attendance.TimesheetApprove, Modules.Attendance),
        new("attendance.shifts", "attendance", "Shifts", "الورديات", "pi pi-sliders-h", "/attendance/shifts", 4, Permissions.Attendance.ShiftManage, Modules.Attendance),
        new("attendance.roster", "attendance", "Roster", "جدول المناوبات", "pi pi-th-large", "/attendance/roster", 5, Permissions.Attendance.RosterManage, Modules.Attendance),
        new("attendance.rosterSetup", "attendance", "Roster setup", "إعداد المناوبات", "pi pi-sync", "/attendance/roster-setup", 6, Permissions.Attendance.ShiftManage, Modules.Attendance),

        new("payroll", null, "Payroll", "الرواتب", "pi pi-wallet", null, 60, Permissions.Payroll.View, Modules.Payroll, Group: true, Accent: "#EF4444"),
        new("payroll.runs", "payroll", "Payroll runs", "مسيرات الرواتب", "pi pi-play", "/payroll/runs", 1, Permissions.Payroll.View, Modules.Payroll),
        new("payroll.adjustments", "payroll", "Adjustments", "التسويات", "pi pi-plus-circle", "/payroll/adjustments", 2, Permissions.Payroll.AdjustmentManage, Modules.Payroll),
        new("payroll.loans", "payroll", "Loans & advances", "القروض والسلف", "pi pi-money-bill", "/payroll/loans", 3, Permissions.Payroll.LoanManage, Modules.Payroll),
        new("payroll.glMappings", "payroll", "GL accounts", "حسابات الأستاذ العام", "pi pi-book", "/payroll/gl-mappings", 9, Permissions.Payroll.ComponentManage, Modules.Payroll),
        new("payroll.yearEnd", "payroll", "Year-end statements", "كشوف نهاية السنة", "pi pi-calendar", "/payroll/year-end", 8, Permissions.Payroll.View, Modules.Payroll),
        new("payroll.taxProfiles", "payroll", "Tax profiles", "الملفات الضريبية", "pi pi-percentage", "/payroll/tax-profiles", 7, Permissions.Payroll.TaxProfileManage, Modules.Payroll),
        new("payroll.settlements", "payroll", "Final settlements", "التسويات النهائية", "pi pi-sign-out", "/payroll/settlements", 4, Permissions.Payroll.SettlementManage, Modules.Payroll),
        new("payroll.components", "payroll", "Pay components", "مكونات الراتب", "pi pi-list-check", "/payroll/components", 5, Permissions.Payroll.ComponentManage, Modules.Payroll),
        new("payroll.structures", "payroll", "Salary structures", "هياكل الرواتب", "pi pi-objects-column", "/payroll/structures", 6, Permissions.Payroll.StructureManage, Modules.Payroll),
        new("payroll.gratuityRules", "payroll", "Gratuity rules", "قواعد مكافأة نهاية الخدمة", "pi pi-calculator", "/payroll/gratuity-rules", 10, Permissions.Payroll.ComponentManage, Modules.Payroll),
        new("payroll.gratuityOpenings", "payroll", "Gratuity openings", "أرصدة المكافأة الافتتاحية", "pi pi-history", "/payroll/gratuity-openings", 11, Permissions.Payroll.SettlementManage, Modules.Payroll),
        new("payroll.provisions", "payroll", "Provisions", "المخصصات", "pi pi-chart-line", "/payroll/provisions", 12, Permissions.Payroll.View, Modules.Payroll),
        new("payroll.recharges", "payroll", "Inter-company recharges", "إعادة التحميل بين الشركات", "pi pi-arrow-right-arrow-left", "/payroll/recharges", 13, Permissions.Payroll.View, Modules.Payroll),
        new("payroll.statutoryRules", "payroll", "Statutory rules", "القواعد النظامية", "pi pi-verified", "/payroll/statutory-rules", 14, Permissions.Payroll.ComponentManage, Modules.Payroll),

        new("assets", null, "Assets", "الأصول", "pi pi-box", null, 70, Permissions.Assets.View, Modules.Assets, Group: true, Accent: "#8B5CF6"),
        new("assets.register", "assets", "Asset register", "سجل الأصول", "pi pi-database", "/assets", 1, Permissions.Assets.View, Modules.Assets),
        new("assets.requests", "assets", "Asset requests", "طلبات الأصول", "pi pi-inbox", "/assets/requests", 2, Permissions.Assets.RequestApprove, Modules.Assets),
        new("assets.categories", "assets", "Categories", "الفئات", "pi pi-tags", "/assets/categories", 3, Permissions.Assets.CategoryManage, Modules.Assets),

        new("services", null, "Service desk", "مكتب الخدمات", "pi pi-ticket", null, 80, Permissions.Settings.FormManage, Modules.Ess, Group: true),
        new("services.requests", "services", "Service requests", "طلبات الخدمة", "pi pi-ticket", "/services/requests", 1, Permissions.Settings.FormManage, Modules.Ess),
        new("services.letters", "services", "Letters", "الخطابات", "pi pi-envelope", "/services/letters", 2, Permissions.Settings.TemplateManage, Modules.Ess),
        new("services.types", "services", "Request types", "أنواع الطلبات", "pi pi-list", "/services/types", 3, Permissions.Settings.FormManage, Modules.Ess),

        new("analytics", null, "Analytics", "التحليلات", "pi pi-chart-line", null, 90, Permissions.Reports.View, Modules.Reports, Group: true, Accent: "#0EA5E9"),
        new("analytics.dashboards", "analytics", "Dashboards", "لوحات المعلومات", "pi pi-chart-pie", "/dashboards", 1, Permissions.Dashboards.View, Modules.Dashboards),
        new("analytics.reports", "analytics", "Reports", "التقارير", "pi pi-file", "/reports", 2, Permissions.Reports.View, Modules.Reports),
        new("analytics.builder", "analytics", "Report builder", "منشئ التقارير", "pi pi-wrench", "/reports/builder", 3, Permissions.Reports.Build, Modules.Reports),

        new("admin", null, "Administration", "الإدارة", "pi pi-cog", null, 100, Permissions.Settings.View, Modules.Core, Group: true, Accent: "#64748B"),
        new("admin.users", "admin", "Users", "المستخدمون", "pi pi-user", "/admin/users", 1, Permissions.Security.UsersView, Modules.Core),
        new("admin.groups", "admin", "Groups & permissions", "المجموعات والصلاحيات", "pi pi-lock", "/admin/groups", 2, Permissions.Security.GroupsManage, Modules.Core),
        new("admin.security", "admin", "Security policy", "سياسة الأمان", "pi pi-shield", "/admin/security", 3, Permissions.Security.PoliciesManage, Modules.Core),
        new("admin.settings", "admin", "Settings", "الإعدادات", "pi pi-sliders-v", "/admin/settings", 4, Permissions.Settings.View, Modules.Core),
        new("admin.workflows", "admin", "Workflows", "مسارات الموافقات", "pi pi-share-alt", "/admin/workflows", 5, Permissions.Workflow.Design, Modules.Workflow),
        new("admin.forms", "admin", "Forms & fields", "النماذج والحقول", "pi pi-pen-to-square", "/admin/forms", 6, Permissions.Settings.FormManage, Modules.Core),
        new("admin.lookups", "admin", "Lookups", "القوائم المرجعية", "pi pi-list", "/admin/lookups", 7, Permissions.Settings.LookupManage, Modules.Core),
        new("admin.menus", "admin", "Menu", "القائمة", "pi pi-bars", "/admin/menus", 8, Permissions.Settings.MenuManage, Modules.Core),
        new("admin.templates", "admin", "Templates", "القوالب", "pi pi-file-edit", "/admin/templates", 9, Permissions.Settings.TemplateManage, Modules.Core),
        new("admin.sequences", "admin", "Numbering", "الترقيم", "pi pi-sort-numeric-up", "/admin/sequences", 10, Permissions.Settings.SequenceManage, Modules.Core),
        new("admin.rules", "admin", "Business rules", "قواعد العمل", "pi pi-code", "/admin/rules", 11, Permissions.Settings.RuleManage, Modules.Core),
        new("admin.branding", "admin", "Branding", "الهوية", "pi pi-palette", "/admin/branding", 12, Permissions.Settings.BrandingManage, Modules.Core),
        new("admin.announcements", "admin", "Announcements", "الإعلانات", "pi pi-megaphone", "/admin/announcements", 13, Permissions.Tenant.Announcements, Modules.Core),
        new("admin.audit", "admin", "Audit log", "سجل التدقيق", "pi pi-history", "/admin/audit", 14, Permissions.Security.AuditView, Modules.Core),
        new("admin.apikeys", "admin", "API keys", "مفاتيح API", "pi pi-key", "/admin/api-keys", 15, Permissions.Security.ApiKeysManage, Modules.Api),
        new("admin.webhooks", "admin", "Webhooks", "خطافات الويب", "pi pi-link", "/admin/webhooks", 16, Permissions.Tenant.Webhooks, Modules.Api),
        new("admin.privacy", "admin", "Privacy & GDPR", "الخصوصية", "pi pi-eye-slash", "/admin/privacy", 17, Permissions.Tenant.Privacy, Modules.Core),
        new("admin.billing", "admin", "Subscription & billing", "الاشتراك والفوترة", "pi pi-credit-card", "/admin/billing", 18, Permissions.Tenant.Billing, Modules.Core),
        new("admin.company", "admin", "Company profile", "ملف الشركة", "pi pi-building", "/admin/company", 19, Permissions.Tenant.Manage, Modules.Core),

        new("platform", null, "Platform", "المنصة", "pi pi-server", null, 200, Permissions.Platform.Admin, null, Group: true, Accent: "#111827"),
        new("platform.tenants", "platform", "Tenants", "المستأجرون", "pi pi-building", "/platform/tenants", 1, Permissions.Platform.Admin, null),
        new("platform.plans", "platform", "Plans", "الخطط", "pi pi-tags", "/platform/plans", 2, Permissions.Platform.Plans, null),
        new("platform.metrics", "platform", "Metrics", "المؤشرات", "pi pi-chart-bar", "/platform/metrics", 3, Permissions.Platform.Metrics, null),
    ];

    private async Task SeedMenuAsync(CancellationToken ct)
    {
        var existing = await db.Set<MenuItem>().IgnoreQueryFilters().Where(m => m.TenantId == null).Select(m => m.Key).ToListAsync(ct);
        foreach (var m in Menu.Where(m => !existing.Contains(m.Key)))
        {
            if (m.Permission is not null && !Permissions.Exists(m.Permission)) throw new InvalidOperationException($"Menu {m.Key} references unknown permission {m.Permission}.");
            db.Add(MenuItem.Create(null, m.Key, m.Parent, L(m.En, m.Ar), m.Icon, m.Route, m.Order, m.Permission, m.Module, m.Accent, m.Group, m.MobileTab));
        }
    }

    // ---------------- Reports ----------------

    private async Task SeedReportsAsync(CancellationToken ct)
    {
        var existing = await db.Set<ReportDefinition>().IgnoreQueryFilters().Where(r => r.TenantId == null).Select(r => r.Code).ToListAsync(ct);
        foreach (var r in StandardReports.All.Where(r => !existing.Contains(r.Code)))
            db.Add(ReportDefinition.Create(null, r.Code, r.Name, r.Category, r.DatasetCode, r.Spec.ToJson(), null, isStandard: true, r.Description));
    }

    // ---------------- Dashboards ----------------

    private static WidgetInput W(WidgetType type, string en, string ar, string metric, int x, int y, int w, int h, object? config = null) =>
        new(type, L(en, ar), "metric:" + metric, JsonSerializer.Serialize(config ?? new { }), x, y, w, h);

    internal static IEnumerable<(string Code, LocalizedText Name, string[] Audience, int Priority, WidgetInput[] Widgets)> DashboardTemplates =>
    [
        ("employee", L("My workspace", "مساحة عملي"), ["employee"], 10,
        [
            W(WidgetType.QuickActions, "Quick actions", "إجراءات سريعة", "approvals.pending", 0, 0, 12, 2, new { actions = new[] { "punch", "leave", "request", "payslip" } }),
            W(WidgetType.Kpi, "Leave balance", "رصيد الإجازات", "my.leave.balance", 0, 2, 4, 3),
            W(WidgetType.Kpi, "Today", "اليوم", "my.attendance.today", 4, 2, 4, 3),
            W(WidgetType.Kpi, "Latest payslip", "آخر قسيمة راتب", "my.payslip.latest", 8, 2, 4, 3),
            W(WidgetType.Bar, "This week", "هذا الأسبوع", "my.attendance.week", 0, 5, 6, 4),
            W(WidgetType.Announcements, "Announcements", "الإعلانات", "announcements", 6, 5, 6, 4),
            W(WidgetType.List, "My open requests", "طلباتي المفتوحة", "my.requests.pending", 0, 9, 4, 4),
            W(WidgetType.List, "Upcoming holidays", "العطلات القادمة", "my.holidays.upcoming", 4, 9, 4, 4),
            W(WidgetType.List, "Celebrations", "المناسبات", "celebrations", 8, 9, 4, 4),
            W(WidgetType.List, "My assets", "عُهدتي", "my.assets", 0, 13, 6, 4),
        ]),
        ("manager", L("My team", "فريقي"), ["manager"], 20,
        [
            W(WidgetType.Kpi, "Pending approvals", "موافقات معلقة", "approvals.pending", 0, 0, 4, 3),
            W(WidgetType.Donut, "Team today", "الفريق اليوم", "team.today", 4, 0, 4, 3),
            W(WidgetType.List, "Upcoming team leave", "إجازات الفريق القادمة", "team.leave.upcoming", 8, 0, 4, 6),
            W(WidgetType.Line, "Late arrivals", "حالات التأخير", "attendance.late.trend", 0, 3, 8, 4),
            W(WidgetType.List, "Celebrations", "المناسبات", "celebrations", 0, 7, 6, 4),
            W(WidgetType.Announcements, "Announcements", "الإعلانات", "announcements", 6, 7, 6, 4),
        ]),
        ("hr", L("HR overview", "نظرة عامة على الموارد البشرية"), ["hr", "admin"], 30,
        [
            W(WidgetType.Kpi, "Headcount", "عدد الموظفين", "headcount.total", 0, 0, 3, 3),
            W(WidgetType.Gauge, "Attrition (12 months)", "معدل الدوران (12 شهرًا)", "attrition.rate", 3, 0, 3, 3),
            W(WidgetType.Kpi, "On leave today", "في إجازة اليوم", "leave.today", 6, 0, 3, 3),
            W(WidgetType.Donut, "Attendance today", "الحضور اليوم", "attendance.today", 9, 0, 3, 3),
            W(WidgetType.Line, "Headcount trend", "اتجاه عدد الموظفين", "headcount.trend", 0, 3, 8, 4, new { months = 12 }),
            W(WidgetType.Pie, "Gender diversity", "التنوع بين الجنسين", "diversity.gender", 8, 3, 4, 4),
            W(WidgetType.Bar, "By department", "حسب القسم", "headcount.department", 0, 7, 8, 4),
            W(WidgetType.List, "Compliance alerts", "تنبيهات الامتثال", "compliance.alerts", 8, 7, 4, 4),
            W(WidgetType.Gauge, "Approval SLA", "الالتزام بمهل الموافقات", "workflow.sla", 0, 11, 4, 3),
        ]),
        ("payroll", L("Payroll", "الرواتب"), ["payroll"], 25,
        [
            W(WidgetType.Table, "Current payroll", "المسير الحالي", "payroll.status", 0, 0, 6, 4),
            W(WidgetType.Line, "Payroll cost", "تكلفة الرواتب", "payroll.cost.trend", 6, 0, 6, 4, new { months = 12 }),
            W(WidgetType.Kpi, "Headcount", "عدد الموظفين", "headcount.total", 0, 4, 4, 3),
            W(WidgetType.List, "Compliance alerts", "تنبيهات الامتثال", "compliance.alerts", 4, 4, 8, 3),
        ]),
        ("assets", L("Assets", "الأصول"), ["asset"], 15,
        [
            W(WidgetType.Donut, "Asset status", "حالة الأصول", "assets.status", 0, 0, 6, 4),
            W(WidgetType.List, "Compliance alerts", "تنبيهات الامتثال", "compliance.alerts", 6, 0, 6, 4),
        ]),
    ];

    private async Task SeedDashboardsAsync(CancellationToken ct)
    {
        var existing = await db.Set<Dashboard>().IgnoreQueryFilters().Where(d => d.TenantId == null).Select(d => d.Code).ToListAsync(ct);
        foreach (var (code, name, audience, priority, widgets) in DashboardTemplates.Where(t => !existing.Contains(t.Code)))
        {
            var d = Dashboard.Create(null, code, name, null, audience, priority);
            d.SetLayout(widgets);
            d.Publish(audience, priority);
            db.Add(d);
        }
    }

    // ---------------- Notification templates ----------------

    private async Task SeedNotificationTemplatesAsync(CancellationToken ct)
    {
        var existing = (await db.Set<NotificationTemplate>().IgnoreQueryFilters().Where(t => t.TenantId == null)
            .Select(t => new { t.EventCode, t.Channel, t.Language }).ToListAsync(ct)).Select(t => (t.EventCode, t.Channel, t.Language)).ToHashSet();
        foreach (var e in DefaultNotificationTemplates.All)
        {
            if (!existing.Contains((e.EventCode, NotificationChannel.InApp, "en")))
                db.Add(NotificationTemplate.Create(null, e.EventCode, NotificationChannel.InApp, "en", e.SubjectEn, e.BodyEn));
            if (!existing.Contains((e.EventCode, NotificationChannel.InApp, "ar")))
                db.Add(NotificationTemplate.Create(null, e.EventCode, NotificationChannel.InApp, "ar", e.SubjectAr, e.BodyAr));
        }
    }
}
