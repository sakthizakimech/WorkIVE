using HCM.Application.Common.Abstractions;
using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Leave;
using HCM.Domain.Notifications;
using HCM.Domain.Organization;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace HCM.Infrastructure.Seeding;

/// <summary>
/// Creates the "demo" tenant: a company with a UAE (Dubai) and an India (Bengaluru) legal entity, departments, 24 employees with
/// contracts, salaries, shifts and opening leave balances, and sign-in accounts for each persona. Runs once (skipped when the tenant exists).
/// Demo sign-ins use the password from Seed:DemoPassword (development default below); never enable demo seeding in production.
/// </summary>
public sealed class DemoDataSeeder(
    HcmDbContext db, IUnitOfWork uow, ITenantContext tenantContext, TenantProvisioner provisioner, IIdentityService identity,
    INumberSequenceService sequences, IFieldEncryptor encryptor, IConfiguration configuration, IClock clock, ILogger<DemoDataSeeder> logger)
{
    public const string Subdomain = "demo";
    public const string EmailDomain = "demo-hcm.example";
    private const string DevelopmentPassword = "Demo@Workive2026";

    private sealed record Person(string First, string Last, Gender Gender, string Nationality, string Title, string Dept, int YearsAgo, decimal Basic, string? Login = null,
        string? Group = null, string? NativeName = null);

    private static readonly Person[] Uae =
    [
        new("Omar", "Al Mansoori", Gender.Male, "AE", "Chief Executive Officer", "EXEC", 8, 60000, "ceo", null, "عمر المنصوري"),
        new("Layla", "Haddad", Gender.Female, "JO", "HR Director", "HR", 6, 32000, "hr", TenantProvisioner.GroupCodes.Hr, "ليلى حداد"),
        new("Ahmed", "Khan", Gender.Male, "PK", "HR Officer", "HR", 2, 12000),
        new("Fatima", "Al Hashimi", Gender.Female, "AE", "Finance Manager", "FIN", 5, 30000, "finance", TenantProvisioner.GroupCodes.Finance, "فاطمة الهاشمي"),
        new("Rahul", "Menon", Gender.Male, "IN", "Payroll Specialist", "FIN", 3, 14000, "payroll", TenantProvisioner.GroupCodes.Payroll),
        new("Sara", "Youssef", Gender.Female, "EG", "Sales Manager", "SALES", 4, 26000, "manager", null, "سارة يوسف"),
        new("John", "Mathews", Gender.Male, "GB", "Account Executive", "SALES", 1, 15000, "employee"),
        new("Mariam", "Saeed", Gender.Female, "AE", "Account Executive", "SALES", 2, 16000, null, null, "مريم سعيد"),
        new("Carlos", "Reyes", Gender.Male, "PH", "Operations Manager", "OPS", 5, 22000),
        new("Aisha", "Rahman", Gender.Female, "BD", "Operations Coordinator", "OPS", 1, 8000),
        new("Khalid", "Nasser", Gender.Male, "SA", "IT Manager", "IT", 4, 24000, "it", TenantProvisioner.GroupCodes.ItAssets, "خالد ناصر"),
        new("Priya", "Iyer", Gender.Female, "IN", "Systems Administrator", "IT", 2, 13000),
    ];

    private static readonly Person[] India =
    [
        new("Vikram", "Rao", Gender.Male, "IN", "Country Head – India", "EXEC", 7, 450000, "india.head"),
        new("Ananya", "Sharma", Gender.Female, "IN", "HR Business Partner", "HR", 4, 150000, "india.hr", TenantProvisioner.GroupCodes.Hr),
        new("Arjun", "Patel", Gender.Male, "IN", "Engineering Manager", "ENG", 5, 280000, "india.manager"),
        new("Sneha", "Kulkarni", Gender.Female, "IN", "Senior Software Engineer", "ENG", 3, 180000),
        new("Karthik", "Subramanian", Gender.Male, "IN", "Software Engineer", "ENG", 1, 95000, "india.employee"),
        new("Divya", "Nair", Gender.Female, "IN", "Software Engineer", "ENG", 2, 105000),
        new("Rohan", "Gupta", Gender.Male, "IN", "QA Engineer", "ENG", 1, 75000),
        new("Meera", "Joshi", Gender.Female, "IN", "Product Manager", "ENG", 3, 210000),
        new("Aditya", "Verma", Gender.Male, "IN", "Accountant", "FIN", 2, 70000),
        new("Pooja", "Reddy", Gender.Female, "IN", "Customer Success Lead", "OPS", 3, 110000),
        new("Siddharth", "Das", Gender.Male, "IN", "Support Engineer", "OPS", 1, 55000),
        new("Kavya", "Pillai", Gender.Female, "IN", "Recruiter", "HR", 1, 60000),
    ];

    public async Task SeedAsync(CancellationToken ct)
    {
        if (await db.Set<Tenant>().IgnoreQueryFilters().AnyAsync(t => t.Subdomain == Subdomain, ct)) return;
        var password = configuration["Seed:DemoPassword"] is { Length: >= 10 } configured ? configured : DevelopmentPassword;
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(now);

        var plan = await db.Set<Plan>().Include(p => p.Prices).FirstAsync(p => p.Code == "enterprise", ct);
        var tenant = Tenant.Create("Workive Demo Group", Subdomain, "AED", "en", "Asia/Dubai", "AE", $"admin@{EmailDomain}");
        db.Add(tenant);
        var sub = Subscription.StartTrial(tenant.Id, plan, "AED", 50, now);
        sub.Activate(BillingCycle.Annual, plan, now);
        db.Add(sub);
        tenant.Activate();
        tenant.AdvanceOnboarding(Application.Features.Tenancy.OnboardingSteps.Final);
        await uow.SaveChangesAsync(ct);

        using var scope = tenantContext.BeginScope(tenant.Id, plan.Code);
        await provisioner.ProvisionAsync(tenant.Id, "AE", "AED", ct);
        await provisioner.AddCountryAsync(tenant.Id, "IN", ct);

        // ---- Organisation ----
        var ae = LegalEntity.Create(tenant.Id, "AE01", "Workive Demo FZ-LLC", "AE", "AED", "Asia/Dubai", "DMCC-123456", "100123456700003",
            new Address("Unit 1203, Jumeirah Bay Tower X2", null, "Dubai", "Dubai", null, "AE"));
        var inEntity = LegalEntity.Create(tenant.Id, "IN01", "Workive Demo India Pvt Ltd", "IN", "INR", "Asia/Kolkata", "U72900KA2019PTC123456", "29ABCDE1234F1Z5",
            new Address("4th Floor, Prestige Tech Park, Outer Ring Road", null, "Bengaluru", "Karnataka", "560103", "IN"));
        db.AddRange(ae, inEntity);
        var dubai = Branch.Create(tenant.Id, ae.Id, "DXB", "Dubai HQ", "Asia/Dubai");
        var blr = Branch.Create(tenant.Id, inEntity.Id, "BLR", "Bengaluru", "Asia/Kolkata");
        db.AddRange(dubai, blr);

        var deptNames = new Dictionary<string, string>
        {
            ["EXEC"] = "Executive Office", ["HR"] = "Human Resources", ["FIN"] = "Finance", ["SALES"] = "Sales", ["OPS"] = "Operations", ["IT"] = "Information Technology",
            ["ENG"] = "Engineering"
        };
        var aeDepts = new Dictionary<string, Department>();
        foreach (var code in new[] { "EXEC", "HR", "FIN", "SALES", "OPS", "IT" })
            aeDepts[code] = Department.Create(tenant.Id, ae.Id, $"AE-{code}", deptNames[code], branchId: dubai.Id);
        var inDepts = new Dictionary<string, Department>();
        foreach (var code in new[] { "EXEC", "HR", "FIN", "ENG", "OPS" })
            inDepts[code] = Department.Create(tenant.Id, inEntity.Id, $"IN-{code}", deptNames[code], branchId: blr.Id);
        db.AddRange(aeDepts.Values);
        db.AddRange(inDepts.Values);
        await uow.SaveChangesAsync(ct);

        // ---- People ----
        var shift = await db.Set<Shift>().FirstAsync(s => s.TenantId == tenant.Id && s.Code == "GENERAL", ct);
        var groups = await db.Set<UserGroup>().Include(g => g.Members).Where(g => g.TenantId == tenant.Id).ToDictionaryAsync(g => g.Code, ct);
        var annual = await db.Set<LeaveType>().Where(t => t.TenantId == tenant.Id && (t.Code == "AL_AE" || t.Code == "EL_IN")).ToDictionaryAsync(t => t.Code, ct);

        var aeEmployees = await HireAsync(tenant.Id, Uae, ae, dubai, aeDepts, "AED", shift, today, ct);
        var inEmployees = await HireAsync(tenant.Id, India, inEntity, blr, inDepts, "INR", shift, today, ct);

        // Reporting lines: CEO ← department heads ← staff; the India country head reports to the CEO.
        var ceo = aeEmployees[0].Employee;
        LinkManagers(aeEmployees, ceo, aeDepts, today);
        var indiaHead = inEmployees[0].Employee;
        indiaHead.ChangeManager(ceo.Id, today);
        LinkManagers(inEmployees, indiaHead, inDepts, today);

        // Opening annual leave balances for the current year.
        foreach (var (emp, _) in aeEmployees)
            db.Add(LeaveLedgerEntry.Create(tenant.Id, emp.Id, annual["AL_AE"].Id, today.Year, new DateOnly(today.Year, 1, 1), LeaveLedgerEntryType.Opening, 12, notes: "Demo opening balance"));
        foreach (var (emp, _) in inEmployees)
            db.Add(LeaveLedgerEntry.Create(tenant.Id, emp.Id, annual["EL_IN"].Id, today.Year, new DateOnly(today.Year, 1, 1), LeaveLedgerEntryType.Opening, 8, notes: "Demo opening balance"));

        db.Add(Announcement.Create(tenant.Id, LocalizedText.Of("Welcome to WorkIVE HCM", "مرحبًا بكم في WorkIVE"),
            LocalizedText.Of("Explore self-service, approvals, dashboards and reports. This is demo data.", "استكشف الخدمة الذاتية والموافقات ولوحات المعلومات والتقارير. هذه بيانات تجريبية."),
            now.AddMinutes(-1), null, AnnouncementAudienceType.Everyone, [], pinned: true, push: false));
        await uow.SaveChangesAsync(ct);

        // ---- Sign-ins ----
        var admin = await identity.CreateUserAsync(tenant.Id, $"admin@{EmailDomain}", "Demo Administrator", null, "en", null, true, password, ct);
        AddToGroup(groups, TenantProvisioner.GroupCodes.Hr, admin.UserId);
        foreach (var (emp, person) in aeEmployees.Concat(inEmployees).Where(x => x.Person.Login is not null))
        {
            var culture = person.NativeName is not null && person.Nationality is "AE" or "SA" or "JO" or "EG" ? "ar" : "en";
            var user = await identity.CreateUserAsync(tenant.Id, $"{person.Login}@{EmailDomain}", $"{person.First} {person.Last}", emp.Id, culture, null, false, password, ct);
            emp.LinkUser(user.UserId);
            AddToGroup(groups, TenantProvisioner.GroupCodes.Employee, user.UserId);
            AddToGroup(groups, TenantProvisioner.GroupCodes.Manager, user.UserId);
            if (person.Group is not null) AddToGroup(groups, person.Group, user.UserId);
        }
        await uow.SaveChangesAsync(ct);
        logger.LogInformation("Demo tenant '{Subdomain}' created with {Count} employees", Subdomain, aeEmployees.Count + inEmployees.Count);
    }

    private async Task<List<(Employee Employee, Person Person)>> HireAsync(Guid tenantId, Person[] people, LegalEntity le, Branch branch,
        Dictionary<string, Department> depts, string currency, Shift shift, DateOnly today, CancellationToken ct)
    {
        var result = new List<(Employee, Person)>();
        var i = 0;
        foreach (var p in people)
        {
            i++;
            var hireDate = new DateOnly(today.Year - p.YearsAgo, ((i * 5) % 12) + 1, Math.Min(28, i * 2));
            if (hireDate > today) hireDate = today.AddMonths(-1);
            var number = await sequences.NextAsync("EMPLOYEE", ct, le.Code);
            var email = $"{p.First}.{p.Last}".ToLowerInvariant().Replace(' ', '.') + "@" + EmailDomain;
            var job = new JobDetails(le.Id, branch.Id, depts[p.Dept].Id, null, null, null, null, null, p.Title);
            var dob = new DateOnly(today.Year - 26 - (i * 3 % 20), (i % 12) + 1, (i * 3 % 27) + 1);
            var emp = Employee.Hire(tenantId, number, new PersonName(p.First, null, p.Last, p.NativeName), email, hireDate, EmploymentType.FullTime, job,
                le.CountryCode, probationMonths: 6, p.Gender, dob, p.Nationality, le.CountryCode == "AE" ? $"+97150{1000000 + i * 7919}" : $"+9198{10000000 + i * 7919}");
            if (hireDate.AddMonths(6) <= today) emp.ConfirmProbation(hireDate.AddMonths(6));
            emp.AddContract(await sequences.NextAsync("CONTRACT", ct, le.Code), ContractType.Unlimited, EmploymentType.FullTime, hireDate, null,
                le.CountryCode == "AE" ? 30 : 60, 6, le.CountryCode == "AE" ? 48 : 45, null);
            var components = le.CountryCode == "AE"
                ? new List<(string, decimal)> { ("BASIC", p.Basic), ("HOUSING", Math.Round(p.Basic * 0.4m)), ("TRANSPORT", Math.Round(p.Basic * 0.1m)) }
                : [("BASIC", p.Basic), ("CONVEYANCE", 1600), ("SPECIAL", Math.Round(p.Basic * 0.3m))];
            emp.ChangeSalary(currency, hireDate, SalaryChangeReason.Hire, components);
            emp.AddBankAccount(le.CountryCode == "AE" ? "Emirates NBD" : "HDFC Bank", $"{p.First} {p.Last}",
                encryptor.Encrypt(le.CountryCode == "AE" ? $"10{i:D2}4567890{i:D2}" : $"5010{i:D4}987654"),
                le.CountryCode == "AE" ? $"AE07026000{i:D2}45678901{i:D2}34" : null, le.CountryCode == "AE" ? "302620122" : "HDFC0000123", null, currency, makePrimary: true);
            db.Add(emp);
            db.Add(ShiftAssignment.Create(tenantId, emp.Id, shift.Id, hireDate, null));
            result.Add((emp, p));
        }
        await uow.SaveChangesAsync(ct);
        return result;
    }

    private static void LinkManagers(List<(Employee Employee, Person Person)> staff, Employee head, Dictionary<string, Department> depts, DateOnly today)
    {
        var deptHeads = staff.Skip(1).GroupBy(s => s.Person.Dept).ToDictionary(g => g.Key, g => g.First().Employee);
        foreach (var (dept, deptHead) in deptHeads)
        {
            deptHead.ChangeManager(head.Id, today);
            depts[dept].AssignHead(deptHead.Id);
        }
        if (depts.TryGetValue("EXEC", out var exec)) exec.AssignHead(head.Id);
        foreach (var (emp, person) in staff.Skip(1))
            if (deptHeads.TryGetValue(person.Dept, out var mgr) && mgr.Id != emp.Id) emp.ChangeManager(mgr.Id, today);
    }

    private static void AddToGroup(Dictionary<string, UserGroup> groups, string code, Guid userId)
    {
        if (groups.TryGetValue(code, out var g)) g.AddMember(userId);
    }
}
