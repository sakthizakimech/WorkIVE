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
/// Creates the "mnc" tenant: Meridian Global Group, a fictional multinational with legal entities in the UAE, Saudi Arabia, India,
/// the United Kingdom, Singapore and the United States (11 branches, about 170 employees). Group executives sit above country
/// organisations; each country has a head, a country-scoped HR lead, a line manager and an employee persona that can sign in.
/// Runs once with Seed:Demo (skipped when the tenant exists); sign-ins use Seed:DemoPassword like the "demo" tenant.
/// </summary>
public sealed class MncDemoSeeder(
    HcmDbContext db, IUnitOfWork uow, ITenantContext tenantContext, TenantProvisioner provisioner, IIdentityService identity,
    INumberSequenceService sequences, IFieldEncryptor encryptor, IConfiguration configuration, IClock clock, ILogger<MncDemoSeeder> logger)
{
    public const string Subdomain = "mnc";
    public const string EmailDomain = "mnc-hcm.example";
    private const string DevelopmentPassword = "Demo@Workive2026";

    /// <summary>A person to hire. <paramref name="Role"/> grants a group (HR is scoped to the country unless <paramref name="Global"/>).</summary>
    private sealed record Person(string First, string Last, Gender Gender, string Nationality, string Title, string Dept, int YearsAgo, decimal Basic,
        string? Login = null, string? Role = null, bool Global = false, string? Native = null, int Branch = 0);

    private sealed record BranchSetup(string Code, string Name, string City, string? State, string? PostalCode);

    private sealed record CountrySetup(string Country, string EntityCode, string EntityName, string Currency, string TimeZone, string Registration, string TaxNumber,
        string Street, BranchSetup[] Branches, string[] Departments, string AnnualLeave, decimal OpeningDays, int ProbationMonths, int NoticeDays,
        decimal WeeklyHours, string ShiftCode, string Bank, string Swift, string PhonePrefix, Person[] Leaders, (string Title, string Dept, decimal Basic)[] Roles,
        string[] Nationalities, int Staff);

    private static readonly Dictionary<string, string> DepartmentNames = new()
    {
        ["EXEC"] = "Executive Office", ["HR"] = "Human Resources", ["FIN"] = "Finance", ["SALES"] = "Sales", ["OPS"] = "Operations",
        ["IT"] = "Information Technology", ["ENG"] = "Engineering", ["MKT"] = "Marketing"
    };

    // ---- Name pools (fictional people) ----
    private static readonly Dictionary<string, (string[] Male, string[] Female, string[] Last)> Names = new()
    {
        ["AE"] = (["Hamdan", "Rashid", "Saeed", "Sultan", "Majid"], ["Hessa", "Noura", "Shamma", "Alia", "Maitha"], ["Al Falasi", "Al Nuaimi", "Al Suwaidi", "Al Ketbi", "Al Mazrouei"]),
        ["SA"] = (["Abdullah", "Faisal", "Turki", "Saud", "Nasser", "Majed", "Fahad", "Yousef", "Bandar", "Rakan"],
                  ["Nora", "Reem", "Lama", "Haya", "Sara", "Dana", "Jawaher", "Raghad", "Shahad", "Abeer"],
                  ["Al Qahtani", "Al Otaibi", "Al Ghamdi", "Al Harbi", "Al Shehri", "Al Dossari", "Al Mutairi", "Al Zahrani", "Al Anazi", "Al Subaie"]),
        ["IN"] = (["Arjun", "Rohan", "Karthik", "Vikram", "Aditya", "Siddharth", "Rahul", "Nikhil", "Varun", "Akash", "Pranav", "Harish"],
                  ["Ananya", "Priya", "Sneha", "Divya", "Meera", "Kavya", "Pooja", "Neha", "Shreya", "Isha", "Lakshmi", "Swathi"],
                  ["Sharma", "Patel", "Iyer", "Nair", "Reddy", "Gupta", "Rao", "Kulkarni", "Menon", "Das", "Joshi", "Verma", "Bhat", "Chatterjee"]),
        ["GB"] = (["James", "Oliver", "Harry", "George", "Thomas", "William", "Jack", "Samuel"], ["Emily", "Charlotte", "Sophie", "Olivia", "Amelia", "Grace", "Hannah", "Lucy"],
                  ["Smith", "Jones", "Taylor", "Brown", "Wilson", "Evans", "Roberts", "Walker", "Wright", "Hughes"]),
        ["SG"] = (["Wei Jie", "Jun Hao", "Darren", "Ryan", "Marcus", "Zhi Hao"], ["Hui Min", "Jia Hui", "Xin Yi", "Rachel", "Michelle", "Wen Ting"],
                  ["Tan", "Lim", "Lee", "Ng", "Wong", "Goh", "Chua", "Ong"]),
        ["US"] = (["Michael", "David", "Christopher", "Daniel", "Matthew", "Andrew", "Joshua", "Ethan"], ["Jessica", "Ashley", "Sarah", "Jennifer", "Megan", "Lauren", "Rachel", "Brittany"],
                  ["Johnson", "Williams", "Miller", "Davis", "Garcia", "Martinez", "Anderson", "Moore", "Jackson", "Thompson"]),
        ["PH"] = (["Jose", "Mark", "Paolo"], ["Maria", "Kristine", "Joy"], ["Santos", "Reyes", "Cruz", "Bautista"]),
        ["EG"] = (["Mostafa", "Karim", "Tarek"], ["Nour", "Salma", "Yasmin"], ["Hassan", "Mahmoud", "Fathy", "Abdelaziz"]),
        ["PK"] = (["Imran", "Bilal", "Usman"], ["Ayesha", "Hira", "Sana"], ["Khan", "Qureshi", "Malik", "Butt"]),
        ["JO"] = (["Zaid", "Laith", "Omar"], ["Rania", "Dima", "Tala"], ["Haddad", "Khoury", "Nassar", "Masri"]),
        ["MY"] = (["Aiman", "Hafiz", "Wei Ming"], ["Nur Aisyah", "Siti", "Mei Ling"], ["Ibrahim", "Rahman", "Chong", "Yusof"]),
        ["MX"] = (["Carlos", "Luis", "Diego"], ["Sofia", "Valeria", "Camila"], ["Hernandez", "Lopez", "Gonzalez", "Ramirez"]),
        ["FR"] = (["Lucas", "Hugo", "Louis"], ["Camille", "Chloé", "Manon"], ["Martin", "Bernard", "Dubois", "Moreau"]),
    };

    private static CountrySetup[] Countries() =>
    [
        new("AE", "AE01", "Meridian Gulf FZ-LLC", "AED", "Asia/Dubai", "DMCC-778812", "100778812400003", "Level 22, Almas Tower, Jumeirah Lakes Towers",
            [new("DXB", "Dubai (Group HQ)", "Dubai", "Dubai", null), new("AUH", "Abu Dhabi", "Abu Dhabi", "Abu Dhabi", null)],
            ["EXEC", "HR", "FIN", "SALES", "OPS", "IT"], "AL_AE", 14, 6, 30, 48, "GENERAL", "Emirates NBD", "EBILAEAD", "+97150",
            [
                new("Omar", "Al Mansoori", Gender.Male, "AE", "Group Chief Executive Officer", "EXEC", 12, 95000, "ceo", Global: true, Native: "عمر المنصوري"),
                new("Layla", "Haddad", Gender.Female, "JO", "Group Chief People Officer", "HR", 9, 62000, "chro", "HR", Global: true, Native: "ليلى حداد"),
                new("Khalid", "Nasser", Gender.Male, "SA", "Group IT Director", "IT", 7, 52000, "it", "IT", Global: true, Native: "خالد ناصر"),
                new("Mariam", "Al Hashimi", Gender.Female, "AE", "General Manager – UAE", "EXEC", 8, 58000, "ae.head", Native: "مريم الهاشمي"),
                new("Ahmed", "Khan", Gender.Male, "PK", "HR Manager – UAE", "HR", 5, 26000, "ae.hr", "HR"),
                new("Sara", "Youssef", Gender.Female, "EG", "Sales Director – UAE", "SALES", 6, 38000, "ae.manager", Native: "سارة يوسف"),
                new("John", "Mathews", Gender.Male, "GB", "Account Executive", "SALES", 2, 16000, "ae.employee"),
                new("Carlos", "Reyes", Gender.Male, "PH", "Operations Manager", "OPS", 5, 24000),
                new("Fatima", "Al Zaabi", Gender.Female, "AE", "Finance Manager – UAE", "FIN", 4, 30000, Native: "فاطمة الزعابي"),
            ],
            [("Account Executive", "SALES", 15000), ("Business Development Manager", "SALES", 26000), ("Operations Coordinator", "OPS", 9000), ("Logistics Officer", "OPS", 11000),
             ("Accountant", "FIN", 13000), ("Systems Administrator", "IT", 14000), ("HR Officer", "HR", 12000), ("Customer Success Specialist", "SALES", 12000)],
            ["AE", "IN", "PK", "PH", "EG", "JO", "GB"], 24),

        new("SA", "SA01", "Meridian Arabia LLC", "SAR", "Asia/Riyadh", "CR 1010778812", "310778812400003", "King Fahd Road, Al Olaya District",
            [new("RUH", "Riyadh", "Riyadh", "Riyadh", "12214"), new("JED", "Jeddah", "Jeddah", "Makkah", "23431")],
            ["EXEC", "HR", "FIN", "SALES", "OPS"], "AL_SA", 10, 3, 60, 48, "GEN_SA", "Al Rajhi Bank", "RJHISARI", "+96655",
            [
                new("Faisal", "Al Qahtani", Gender.Male, "SA", "Country Manager – Saudi Arabia", "EXEC", 7, 65000, "sa.head", Native: "فيصل القحطاني"),
                new("Reem", "Al Otaibi", Gender.Female, "SA", "HR Business Partner – Saudi Arabia", "HR", 4, 28000, "sa.hr", "HR", Native: "ريم العتيبي"),
                new("Turki", "Al Ghamdi", Gender.Male, "SA", "Regional Sales Manager", "SALES", 5, 34000, "sa.manager", Native: "تركي الغامدي"),
                new("Nora", "Al Harbi", Gender.Female, "SA", "Sales Executive", "SALES", 1, 14000, "sa.employee", Native: "نورة الحربي", Branch: 1),
                new("Mostafa", "Hassan", Gender.Male, "EG", "Finance Manager – Saudi Arabia", "FIN", 6, 26000),
            ],
            [("Sales Executive", "SALES", 13000), ("Key Account Manager", "SALES", 22000), ("Government Relations Officer", "OPS", 15000), ("Operations Specialist", "OPS", 12000),
             ("Accountant", "FIN", 12000), ("Recruitment Specialist", "HR", 13000), ("Customer Service Representative", "OPS", 9000)],
            ["SA", "SA", "SA", "IN", "EG", "PK", "PH"], 17),

        new("IN", "IN01", "Meridian Technologies India Pvt Ltd", "INR", "Asia/Kolkata", "U72900KA2018PTC778812", "29AACCM7788C1Z2", "Tower B, Embassy Tech Village, Outer Ring Road",
            [new("BLR", "Bengaluru (Delivery Centre)", "Bengaluru", "KA", "560103"), new("BOM", "Mumbai", "Mumbai", "MH", "400051")],
            ["EXEC", "HR", "FIN", "ENG", "OPS", "IT"], "EL_IN", 8, 6, 60, 45, "GEN_IN", "HDFC Bank", "HDFCINBB", "+9198",
            [
                new("Vikram", "Rao", Gender.Male, "IN", "Managing Director – India", "EXEC", 9, 650000, "in.head"),
                new("Rahul", "Menon", Gender.Male, "IN", "Group Payroll Lead", "FIN", 6, 240000, "payroll", "PAYROLL", Global: true),
                new("Ananya", "Sharma", Gender.Female, "IN", "HR Head – India", "HR", 5, 260000, "in.hr", "HR"),
                new("Arjun", "Patel", Gender.Male, "IN", "Director of Engineering", "ENG", 7, 420000, "in.manager"),
                new("Karthik", "Subramanian", Gender.Male, "IN", "Software Engineer", "ENG", 1, 95000, "in.employee"),
                new("Meera", "Joshi", Gender.Female, "IN", "Finance Controller – India", "FIN", 4, 210000, Branch: 1),
            ],
            [("Software Engineer", "ENG", 95000), ("Senior Software Engineer", "ENG", 175000), ("QA Engineer", "ENG", 80000), ("DevOps Engineer", "ENG", 150000),
             ("Product Manager", "ENG", 230000), ("Data Analyst", "OPS", 90000), ("Support Engineer", "OPS", 60000), ("Accountant", "FIN", 70000),
             ("Recruiter", "HR", 65000), ("IT Support Engineer", "IT", 55000)],
            ["IN"], 36),

        new("GB", "GB01", "Meridian Europe Ltd", "GBP", "Europe/London", "Company No. 11778812", "GB 778 8124 12", "30 St Mary Axe",
            [new("LON", "London (EMEA HQ)", "London", "England", "EC3A 8BF"), new("MAN", "Manchester", "Manchester", "England", "M1 3BE")],
            ["EXEC", "HR", "FIN", "SALES", "MKT"], "AL_GB", 12, 6, 30, 37.5m, "GEN_GB", "Barclays", "BARCGB22", "+447700",
            [
                new("Charlotte", "Evans", Gender.Female, "GB", "Group Chief Financial Officer", "FIN", 8, 16500, "cfo", "FINANCE", Global: true),
                new("James", "Walker", Gender.Male, "GB", "Managing Director – UK & Europe", "EXEC", 6, 14000, "uk.head"),
                new("Sophie", "Hughes", Gender.Female, "GB", "HR Manager – UK", "HR", 4, 5600, "uk.hr", "HR"),
                new("Oliver", "Wright", Gender.Male, "GB", "Head of Sales – EMEA", "SALES", 5, 8800, "uk.manager"),
                new("Amelia", "Roberts", Gender.Female, "GB", "Account Manager", "SALES", 1, 3900, "uk.employee", Branch: 1),
                new("Camille", "Martin", Gender.Female, "FR", "Marketing Manager", "MKT", 3, 5200),
            ],
            [("Account Manager", "SALES", 3800), ("Business Development Representative", "SALES", 2900), ("Marketing Executive", "MKT", 3100), ("Content Strategist", "MKT", 3400),
             ("Financial Analyst", "FIN", 4200), ("HR Advisor", "HR", 3300), ("Solutions Consultant", "SALES", 5200)],
            ["GB", "GB", "GB", "IN", "FR"], 17),

        new("SG", "SG01", "Meridian Asia Pacific Pte Ltd", "SGD", "Asia/Singapore", "UEN 201877881K", "M2-0778812-4", "8 Marina View, Asia Square Tower 1",
            [new("SIN", "Singapore (APAC HQ)", "Singapore", null, "018960")],
            ["EXEC", "HR", "FIN", "SALES", "OPS"], "AL_SG", 7, 6, 30, 44, "GEN_SG", "DBS Bank", "DBSSSGSG", "+6591",
            [
                new("Wei Jie", "Tan", Gender.Male, "SG", "Managing Director – APAC", "EXEC", 6, 24000, "sg.head"),
                new("Hui Min", "Lim", Gender.Female, "SG", "HR Manager – APAC", "HR", 4, 9000, "sg.hr", "HR"),
                new("Darren", "Ng", Gender.Male, "SG", "Sales Director – APAC", "SALES", 5, 15000, "sg.manager"),
                new("Rachel", "Goh", Gender.Female, "SG", "Account Executive", "SALES", 1, 5200, "sg.employee"),
            ],
            [("Account Executive", "SALES", 5200), ("Regional Account Manager", "SALES", 8200), ("Operations Executive", "OPS", 4600), ("Finance Executive", "FIN", 5400),
             ("HR Executive", "HR", 4800)],
            ["SG", "SG", "MY", "IN"], 12),

        new("US", "US01", "Meridian Americas Inc.", "USD", "America/New_York", "EIN 87-7788124", "87-7788124", "350 Fifth Avenue, Suite 4100",
            [new("NYC", "New York (Americas HQ)", "New York", "NY", "10118"), new("AUS", "Austin", "Austin", "TX", "78701")],
            ["EXEC", "HR", "FIN", "SALES", "ENG"], "PTO_US", 10, 3, 14, 40, "GEN_US", "JPMorgan Chase", "CHASUS33", "+1212555",
            [
                new("Michael", "Anderson", Gender.Male, "US", "President – Americas", "EXEC", 7, 26000, "us.head"),
                new("Jessica", "Moore", Gender.Female, "US", "HR Director – Americas", "HR", 5, 12500, "us.hr", "HR"),
                new("Daniel", "Garcia", Gender.Male, "US", "VP Engineering", "ENG", 6, 19000, "us.manager", Branch: 1),
                new("Lauren", "Thompson", Gender.Female, "US", "Software Engineer", "ENG", 1, 9800, "us.employee", Branch: 1),
            ],
            [("Software Engineer", "ENG", 10500), ("Senior Software Engineer", "ENG", 14000), ("Account Executive", "SALES", 7800), ("Sales Development Representative", "SALES", 5600),
             ("Financial Analyst", "FIN", 7900), ("People Partner", "HR", 7600)],
            ["US", "US", "US", "IN", "MX"], 20),
    ];

    /// <summary>One-time update of an existing demo tenant: payer bank details and statutory identifiers that statutory returns and bank files need.</summary>
    public const string StatutoryDataUpgrade = "2026-12-mnc-demo-statutory-data";

    public const string RegionalDimensionUpgrade = "2026-12-mnc-demo-project-dimension";
    public const string OrgModelUpgrade = "2026-12-mnc-demo-regions-dimensions";

    public async Task BackfillAsync(CancellationToken ct)
    {
        var tenantId = await db.Set<Tenant>().IgnoreQueryFilters().Where(t => t.Subdomain == Subdomain && !t.IsDeleted).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        if (tenantId is null) return;
        using var scope = tenantContext.BeginScope(tenantId.Value);
        await BackfillStatutoryDataAsync(tenantId.Value, ct);
        await SeedOrgModelAsync(tenantId.Value, ct);
        await SeedRegionalDimensionAsync(tenantId.Value, ct);
    }

    /// <summary>A Project dimension that applies only to Asia Pacific companies, to show "applies to".</summary>
    private async Task SeedRegionalDimensionAsync(Guid tenantId, CancellationToken ct)
    {
        if (await db.Set<TenantUpgrade>().AnyAsync(u => u.TenantId == tenantId && u.Key == RegionalDimensionUpgrade, ct)) return;
        var apac = await db.Set<Region>().FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Code == "APAC", ct);
        if (apac is not null && !await db.Set<Dimension>().AnyAsync(d => d.TenantId == tenantId && d.Code == "PROJECT", ct))
        {
            LocalizedText Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };
            var project = Dimension.Create(tenantId, "PROJECT", Text("Project", "المشروع"), "Client project the role is billed to (Asia Pacific only)", false, true, 2);
            project.SetAppliesTo(null, [apac.Id], null);
            db.Add(project);
            db.AddRange(
                DimensionValue.Create(tenantId, project.Id, "ALPHA", Text("Project Alpha", "مشروع ألفا"), null, "P-01"),
                DimensionValue.Create(tenantId, project.Id, "BETA", Text("Project Beta", "مشروع بيتا"), null, "P-02"));
        }
        db.Add(TenantUpgrade.Applied(tenantId, RegionalDimensionUpgrade));
        await uow.SaveChangesAsync(ct);
    }

    /// <summary>Regions (EMEA → GCC, Europe; APAC; Americas), a holding structure over the legal entities and a Business unit dimension.</summary>
    private async Task SeedOrgModelAsync(Guid tenantId, CancellationToken ct)
    {
        if (await db.Set<TenantUpgrade>().AnyAsync(u => u.TenantId == tenantId && u.Key == OrgModelUpgrade, ct)) return;
        LocalizedText Text(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };
        var emea = Region.Create(tenantId, "EMEA", Text("Europe, Middle East & Africa", "أوروبا والشرق الأوسط وأفريقيا"), null, []);
        var regions = new[]
        {
            emea,
            Region.Create(tenantId, "GCC", Text("Gulf (GCC)", "دول الخليج"), emea.Id, ["AE", "SA"]),
            Region.Create(tenantId, "EUROPE", Text("Europe", "أوروبا"), emea.Id, ["GB"]),
            Region.Create(tenantId, "APAC", Text("Asia Pacific", "آسيا والمحيط الهادئ"), null, ["IN", "SG"]),
            Region.Create(tenantId, "AMER", Text("Americas", "الأمريكتان"), null, ["US"])
        };
        db.AddRange(regions);

        var bu = Dimension.Create(tenantId, "BU", Text("Business unit", "وحدة الأعمال"), "Profit-and-loss owner of the role", false, true, 1);
        db.Add(bu);
        var units = new Dictionary<string, DimensionValue>
        {
            ["CORP"] = DimensionValue.Create(tenantId, bu.Id, "CORP", Text("Corporate", "الإدارة العامة"), null, "100"),
            ["COMM"] = DimensionValue.Create(tenantId, bu.Id, "COMM", Text("Commercial", "التجاري"), null, "200"),
            ["TECH"] = DimensionValue.Create(tenantId, bu.Id, "TECH", Text("Technology", "التقنية"), null, "300"),
            ["OPS"] = DimensionValue.Create(tenantId, bu.Id, "OPS", Text("Operations", "العمليات"), null, "400")
        };
        db.AddRange(units.Values);
        var unitOf = new Dictionary<string, string> { ["EXEC"] = "CORP", ["HR"] = "CORP", ["FIN"] = "CORP", ["IT"] = "TECH", ["ENG"] = "TECH", ["SALES"] = "COMM", ["MKT"] = "COMM", ["OPS"] = "OPS" };

        // The UAE entity is the group holding company.
        var entities = await db.Set<LegalEntity>().Where(l => l.TenantId == tenantId).ToListAsync(ct);
        var holding = entities.FirstOrDefault(l => l.CountryCode == "AE");
        foreach (var le in entities.Where(l => holding is not null && l.Id != holding.Id && l.ParentId is null)) le.SetParent(holding!.Id);

        var departments = await db.Set<Department>().Where(d => d.TenantId == tenantId).ToDictionaryAsync(d => d.Id, d => d.Code, ct);
        var people = await db.Set<Employee>().Include(e => e.Dimensions).Include(e => e.JobHistory).Where(e => e.TenantId == tenantId).ToListAsync(ct);
        foreach (var e in people)
        {
            var code = departments.GetValueOrDefault(e.DepartmentId)?.Split('-').Last();
            if (code is not null && unitOf.TryGetValue(code, out var unit)) e.AssignDimension(bu.Id, units[unit].Id);
        }
        db.Add(TenantUpgrade.Applied(tenantId, OrgModelUpgrade));
        await uow.SaveChangesAsync(ct);
        logger.LogInformation("Demo tenant '{Subdomain}' given regions, a holding structure and business units", Subdomain);
    }

    private async Task BackfillStatutoryDataAsync(Guid tenantId, CancellationToken ct)
    {
        if (await db.Set<TenantUpgrade>().AnyAsync(u => u.TenantId == tenantId && u.Key == StatutoryDataUpgrade, ct)) return;
        var entities = await db.Set<LegalEntity>().Where(l => l.TenantId == tenantId).ToListAsync(ct);
        foreach (var le in entities)
        {
            SetPayerBank(le);
            var people = await db.Set<Employee>().Include(e => e.BankAccounts).Where(e => e.LegalEntityId == le.Id).OrderBy(e => e.EmployeeNumber).ToListAsync(ct);
            var i = 0;
            foreach (var e in people)
            {
                i++;
                if (string.IsNullOrEmpty(e.NationalIdNumber) && string.IsNullOrEmpty(e.TaxIdNumber) && string.IsNullOrEmpty(e.SocialSecurityNumber))
                    e.SetIdentifiers(NationalId(le.CountryCode, i), TaxIdFor(le.CountryCode, i, e.Name.LastName), SocialId(le.CountryCode, i));
                if (e.CustomFieldsJson is "{}" or "" && CountryFields(le.CountryCode, i) is { } fields) e.SetCustomFields(fields);
                if (le.CountryCode == "GB")
                    foreach (var b in e.BankAccounts) b.CorrectDetails(encryptor.Encrypt(UkAccount(i)), "20-00-00");
            }
        }
        db.Add(TenantUpgrade.Applied(tenantId, StatutoryDataUpgrade));
        await uow.SaveChangesAsync(ct);
        logger.LogInformation("Demo tenant '{Subdomain}' updated with statutory identifiers and payer bank details", Subdomain);
    }

    private static void SetPayerBank(LegalEntity le)
    {
        switch (le.CountryCode)
        {
            case "AE": le.SetBankDetails("0000001234567", "302620122", null); break;
            case "US": le.SetBankDetails("1123456789", "021000021", null); break;
            case "SA": le.SetBankDetails("7001234567", "RJHISARI", null); break;
        }
    }

    /// <summary>Country identifiers kept in custom fields: India's UAN and ESI number, the UAE's MOL person ID (WPS).</summary>
    private static string? CountryFields(string country, int i) => country switch
    {
        "IN" => $$"""{"uan":"1010{{i * 7919 % 100000000:D8}}","esiNumber":"31{{i * 104729 % 100000000:D8}}"}""",
        "AE" => $$"""{"molPersonId":"1002{{i * 7919 % 10000000000L:D10}}"}""",
        _ => null
    };
    private static string UkAccount(int i) => $"{(i * 104729) % 100000000:D8}";

    public async Task SeedAsync(CancellationToken ct)
    {
        if (await db.Set<Tenant>().IgnoreQueryFilters().AnyAsync(t => t.Subdomain == Subdomain, ct)) return;
        var password = configuration["Seed:DemoPassword"] is { Length: >= 10 } configured ? configured : DevelopmentPassword;
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var countries = Countries();

        var plan = await db.Set<Plan>().Include(p => p.Prices).FirstAsync(p => p.Code == "enterprise", ct);
        var tenant = Tenant.Create("Meridian Global Group", Subdomain, "USD", "en", "Asia/Dubai", "AE", $"admin@{EmailDomain}");
        db.Add(tenant);
        var sub = Subscription.StartTrial(tenant.Id, plan, "USD", 250, now);
        sub.Activate(BillingCycle.Annual, plan, now);
        db.Add(sub);
        tenant.Activate();
        tenant.AdvanceOnboarding(Application.Features.Tenancy.OnboardingSteps.Final);
        await uow.SaveChangesAsync(ct);

        using var scope = tenantContext.BeginScope(tenant.Id, plan.Code);
        await provisioner.ProvisionAsync(tenant.Id, "AE", "USD", ct);
        foreach (var c in countries.Skip(1)) await provisioner.AddCountryAsync(tenant.Id, c.Country, ct);

        // Country working weeks (the provisioned GENERAL shift follows the UAE's Saturday–Sunday weekend).
        db.AddRange(
            Shift.Create(tenant.Id, "GEN_SA", "Saudi Arabia (08:00–17:00, Fri–Sat off)", new(8, 0), new(17, 0), 60, 15, 15, [DayOfWeek.Friday, DayOfWeek.Saturday]),
            Shift.Create(tenant.Id, "GEN_IN", "India (09:30–18:30, Sun off)", new(9, 30), new(18, 30), 60, 15, 15, [DayOfWeek.Sunday]),
            Shift.Create(tenant.Id, "GEN_GB", "UK (09:00–17:30)", new(9, 0), new(17, 30), 60, 10, 10, [DayOfWeek.Saturday, DayOfWeek.Sunday]),
            Shift.Create(tenant.Id, "GEN_SG", "Singapore (09:00–18:00)", new(9, 0), new(18, 0), 60, 10, 10, [DayOfWeek.Saturday, DayOfWeek.Sunday]),
            Shift.Create(tenant.Id, "GEN_US", "US (09:00–17:30)", new(9, 0), new(17, 30), 30, 10, 10, [DayOfWeek.Saturday, DayOfWeek.Sunday]));
        await uow.SaveChangesAsync(ct);

        var shifts = await db.Set<Shift>().Where(s => s.TenantId == tenant.Id).ToDictionaryAsync(s => s.Code, ct);
        var leaveTypes = await db.Set<LeaveType>().Where(t => t.TenantId == tenant.Id).ToDictionaryAsync(t => t.Code, ct);
        var groups = await db.Set<UserGroup>().Include(g => g.Members).Where(g => g.TenantId == tenant.Id).ToDictionaryAsync(g => g.Code, ct);
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hired = new List<(Employee Employee, Person Person, CountrySetup Country)>();
        Employee? ceo = null;
        var globals = new List<Employee>();

        foreach (var c in countries)
        {
            var le = LegalEntity.Create(tenant.Id, c.EntityCode, c.EntityName, c.Country, c.Currency, c.TimeZone, c.Registration, c.TaxNumber,
                new Address(c.Street, null, c.Branches[0].City, c.Branches[0].State, c.Branches[0].PostalCode, c.Country));
            SetPayerBank(le);
            db.Add(le);
            var branches = c.Branches.Select(b => Branch.Create(tenant.Id, le.Id, b.Code, b.Name, c.TimeZone)).ToList();
            db.AddRange(branches);
            var depts = c.Departments.ToDictionary(d => d, d => Department.Create(tenant.Id, le.Id, $"{c.Country}-{d}", $"{DepartmentNames[d]} – {c.Country}", branchId: branches[0].Id));
            db.AddRange(depts.Values);
            await uow.SaveChangesAsync(ct);

            var people = c.Leaders.Concat(GenerateStaff(c)).ToList();
            var staff = new List<(Employee Employee, Person Person)>();
            var i = 0;
            foreach (var p in people)
            {
                i++;
                var emp = await HireAsync(tenant.Id, c, le, branches, depts, shifts[c.ShiftCode], p, i, today, emails, ct);
                hired.Add((emp, p, c));
                if (p.Login == "ceo") ceo = emp;
                else if (p.Global) globals.Add(emp);
                else staff.Add((emp, p));
            }
            await uow.SaveChangesAsync(ct);

            // Country organisation: country head ← department heads ← staff.
            var head = staff[0].Employee;
            var deptHeads = staff.Skip(1).GroupBy(s => s.Person.Dept).ToDictionary(g => g.Key, g => g.First().Employee);
            depts["EXEC"].AssignHead(head.Id);
            foreach (var (dept, deptHead) in deptHeads)
            {
                deptHead.ChangeManager(head.Id, today);
                depts[dept].AssignHead(deptHead.Id);
            }
            foreach (var (emp, person) in staff.Skip(1))
                if (deptHeads.TryGetValue(person.Dept, out var mgr) && mgr.Id != emp.Id) emp.ChangeManager(mgr.Id, today);

            // Opening annual leave balance for the current year.
            var annual = leaveTypes[c.AnnualLeave];
            foreach (var (emp, _) in staff)
                db.Add(LeaveLedgerEntry.Create(tenant.Id, emp.Id, annual.Id, today.Year, new DateOnly(today.Year, 1, 1), LeaveLedgerEntryType.Opening, c.OpeningDays,
                    notes: "Demo opening balance"));
            await uow.SaveChangesAsync(ct);
        }

        // Group leadership: country heads and group executives report to the group CEO; the payroll lead reports to the CFO.
        var cfo = hired.First(h => h.Person.Login == "cfo").Employee;
        foreach (var h in hired.Where(h => h.Person.Login is { } l && l.EndsWith(".head", StringComparison.Ordinal))) h.Employee.ChangeManager(ceo!.Id, today);
        foreach (var g in globals) g.ChangeManager(g.Id == hired.First(h => h.Person.Login == "payroll").Employee.Id ? cfo.Id : ceo!.Id, today);
        foreach (var h in hired.Where(h => h.Person.Global))
            db.Add(LeaveLedgerEntry.Create(tenant.Id, h.Employee.Id, leaveTypes[h.Country.AnnualLeave].Id, today.Year, new DateOnly(today.Year, 1, 1),
                LeaveLedgerEntryType.Opening, h.Country.OpeningDays, notes: "Demo opening balance"));

        db.Add(Announcement.Create(tenant.Id, LocalizedText.Of("Welcome to Meridian Global Group", "مرحبًا بكم في مجموعة ميريديان العالمية"),
            LocalizedText.Of("Six countries, one HR platform. Explore country payroll, leave and reports. This is demo data.",
                "ست دول ومنصة موارد بشرية واحدة. استكشف الرواتب والإجازات والتقارير لكل دولة. هذه بيانات تجريبية."),
            now.AddMinutes(-1), null, AnnouncementAudienceType.Everyone, [], pinned: true, push: false));
        await uow.SaveChangesAsync(ct);

        // ---- Sign-ins ----
        var admin = await identity.CreateUserAsync(tenant.Id, $"admin@{EmailDomain}", "Group Administrator", null, "en", null, true, password, ct);
        AddToGroup(groups, TenantProvisioner.GroupCodes.Hr, admin.UserId);
        var auditor = await identity.CreateUserAsync(tenant.Id, $"auditor@{EmailDomain}", "External Auditor", null, "en", null, false, password, ct);
        AddToGroup(groups, TenantProvisioner.GroupCodes.Auditor, auditor.UserId);

        foreach (var (emp, person, country) in hired.Where(h => h.Person.Login is not null))
        {
            var culture = person.Native is not null ? "ar" : "en";
            var user = await identity.CreateUserAsync(tenant.Id, $"{person.Login}@{EmailDomain}", $"{person.First} {person.Last}", emp.Id, culture, null, false, password, ct);
            emp.LinkUser(user.UserId);
            AddToGroup(groups, TenantProvisioner.GroupCodes.Employee, user.UserId);
            AddToGroup(groups, TenantProvisioner.GroupCodes.Manager, user.UserId);
            switch (person.Role)
            {
                case "HR" when person.Global: AddToGroup(groups, TenantProvisioner.GroupCodes.Hr, user.UserId, DataScope.All); break;
                case "HR": AddToGroup(groups, TenantProvisioner.GroupCodes.Hr, user.UserId, DataScope.Country, country.Country); break;
                case "PAYROLL": AddToGroup(groups, TenantProvisioner.GroupCodes.Payroll, user.UserId, DataScope.All); break;
                case "FINANCE": AddToGroup(groups, TenantProvisioner.GroupCodes.Finance, user.UserId, DataScope.All); break;
                case "IT": AddToGroup(groups, TenantProvisioner.GroupCodes.ItAssets, user.UserId, DataScope.All); break;
            }
        }
        await uow.SaveChangesAsync(ct);
        logger.LogInformation("Demo tenant '{Subdomain}' created with {Count} employees in {Countries} countries", Subdomain, hired.Count, countries.Length);
    }

    /// <summary>Deterministic staff for a country, cycling through its roles and the name pools of its nationality mix.</summary>
    private static IEnumerable<Person> GenerateStaff(CountrySetup c)
    {
        for (var n = 0; n < c.Staff; n++)
        {
            var (title, dept, basic) = c.Roles[n % c.Roles.Length];
            var nationality = c.Nationalities[n % c.Nationalities.Length];
            var pool = Names[nationality];
            var gender = n % 2 == 0 ? Gender.Female : Gender.Male;
            var first = (gender == Gender.Female ? pool.Female : pool.Male)[n / 2 % (gender == Gender.Female ? pool.Female.Length : pool.Male.Length)];
            var last = pool.Last[(n * 7 + 3) % pool.Last.Length];
            var step = 1m + (n % 5 - 2) * 0.04m; // ±8% spread within a role
            yield return new Person(first, last, gender, nationality, title, dept, 1 + n % 7, Math.Round(basic * step / 10m) * 10m, Branch: n % c.Branches.Length);
        }
    }

    // Demo identifiers in each country's format.
    private static string? NationalId(string country, int i) => country switch
    {
        "AE" => $"784198{i * 7919 % 1000000000:D9}",
        "SA" => $"{(i % 3 == 0 ? 2 : 1)}{i * 104729 % 1000000000:D9}",
        "SG" => $"S{8000000 + i * 7919 % 1000000:D7}{(char)('A' + i % 26)}",
        "IN" => $"{2000 + i % 8000:D4}{i * 7919 % 100000000:D8}",
        _ => null
    };

    private static string? TaxIdFor(string country, int i, string lastName) => country switch
    {
        "IN" => $"{char.ToUpperInvariant(lastName[0])}{(char)('A' + i % 26)}{(char)('A' + i * 7 % 26)}P{char.ToUpperInvariant(lastName[0])}{1000 + i * 37 % 9000:D4}{(char)('A' + i * 3 % 26)}",
        _ => null
    };

    private static string? SocialId(string country, int i) => country switch
    {
        "GB" => $"Q{(char)('A' + i % 23)}{i * 7919 % 1000000:D6}{(char)('A' + i % 4)}",
        "US" => $"{100 + i % 600:D3}-{10 + i % 89:D2}-{1000 + i * 37 % 9000:D4}",
        _ => null
    };

    private async Task<Employee> HireAsync(Guid tenantId, CountrySetup c, LegalEntity le, List<Branch> branches, Dictionary<string, Department> depts, Shift shift,
        Person p, int i, DateOnly today, HashSet<string> emails, CancellationToken ct)
    {
        var hireDate = new DateOnly(today.Year - p.YearsAgo, (i * 5 % 12) + 1, Math.Min(28, (i * 3 % 27) + 1));
        if (hireDate > today) hireDate = today.AddMonths(-2);
        var branch = branches[Math.Min(p.Branch, branches.Count - 1)];
        var setup = c.Branches[Math.Min(p.Branch, c.Branches.Length - 1)];
        var number = await sequences.NextAsync("EMPLOYEE", ct, le.Code);

        var local = $"{p.First}.{p.Last}".ToLowerInvariant().Replace(' ', '.').Replace("é", "e");
        var email = $"{local}@{EmailDomain}";
        for (var k = 2; !emails.Add(email); k++) email = $"{local}{k}@{EmailDomain}";

        var dob = new DateOnly(today.Year - 25 - (p.YearsAgo + i * 3) % 30, (i % 12) + 1, (i * 5 % 27) + 1);
        var job = new JobDetails(le.Id, branch.Id, depts[p.Dept].Id, null, null, null, null, null, p.Title);
        var phone = $"{c.PhonePrefix}{(1000000 + i * 7919) % 10000000:D7}";
        var emp = Employee.Hire(tenantId, number, new PersonName(p.First, null, p.Last, p.Native), email, hireDate, EmploymentType.FullTime, job,
            le.CountryCode, c.ProbationMonths, p.Gender, dob, p.Nationality, phone);
        emp.UpdatePersonalInfo(new PersonName(p.First, null, p.Last, p.Native), null, phone, dob, p.Gender, MaritalStatus.Single, p.Nationality, null,
            new Address($"{10 + i} {setup.City} Residences", null, setup.City, setup.State, setup.PostalCode, c.Country), null, null);
        if (hireDate.AddMonths(c.ProbationMonths) <= today) emp.ConfirmProbation(hireDate.AddMonths(c.ProbationMonths));
        emp.AddContract(await sequences.NextAsync("CONTRACT", ct, le.Code), ContractType.Unlimited, EmploymentType.FullTime, hireDate, null,
            c.NoticeDays, c.ProbationMonths, c.WeeklyHours, null);
        emp.ChangeSalary(c.Currency, hireDate, SalaryChangeReason.Hire, Salary(c.Country, p, setup.Code));
        emp.SetIdentifiers(NationalId(c.Country, i), TaxIdFor(c.Country, i, p.Last), SocialId(c.Country, i));
        if (CountryFields(c.Country, i) is { } fields) emp.SetCustomFields(fields);
        emp.AddBankAccount(c.Bank, $"{p.First} {p.Last}", encryptor.Encrypt(c.Country == "GB" ? UkAccount(i) : $"{(i * 104729) % 1000000000:D9}{i % 100:D2}"),
            c.Country is "AE" or "SA" or "GB" ? $"{c.Country}{(i * 13 % 89) + 10:D2}{(i * 7919L * 1000003) % 100000000000000L:D14}{i % 10000:D4}" : null,
            c.Country switch { "IN" => "HDFC0001234", "GB" => "20-00-00", "US" => "021000021", "SG" => "7171", _ => null }, c.Swift, c.Currency, makePrimary: true);
        db.Add(emp);
        db.Add(ShiftAssignment.Create(tenantId, emp.Id, shift.Id, hireDate, null));
        return emp;
    }

    /// <summary>Monthly salary components by country; percentage-based components (e.g. India HRA) are calculated by payroll.</summary>
    private static List<(string, decimal)> Salary(string country, Person p, string branch)
    {
        var basic = p.Basic;
        var senior = p.Login is not null && (p.Login.EndsWith(".head") || p.Login.EndsWith(".manager") || p.Global);
        return country switch
        {
            "AE" => [("BASIC", basic), ("HOUSING", Math.Round(basic * 0.4m)), ("TRANSPORT", Math.Round(basic * 0.1m))],
            "SA" => [("BASIC", basic), ("HOUSING_SA", Math.Round(basic * 0.25m)), ("TRANSPORT_SA", Math.Round(basic * 0.1m))],
            "IN" => [("BASIC", basic), ("CONVEYANCE", 1600), ("SPECIAL", Math.Round(basic * 0.3m))],
            "GB" => senior
                ? [("BASIC", basic), ("CAR_ALW_GB", 600), .. branch == "LON" ? new[] { ("LONDON_GB", 350m) } : []]
                : [("BASIC", basic), .. branch == "LON" ? new[] { ("LONDON_GB", 350m) } : []],
            "SG" => [("BASIC", basic), ("FIXED_ALW_SG", Math.Round(basic * 0.1m))],
            "US" => [("BASIC", basic), ("STIPEND_US", 100)],
            _ => [("BASIC", basic)]
        };
    }

    private static void AddToGroup(Dictionary<string, UserGroup> groups, string code, Guid userId, DataScope? scope = null, string? scopeValue = null)
    {
        if (groups.TryGetValue(code, out var g)) g.AddMember(userId, scope, scopeValue);
    }
}
