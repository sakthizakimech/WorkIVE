using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Company-level and data-scope access on the multinational demo tenant.</summary>
[Collection(ApiCollection.Name)]
public class AccessScopeTests(ApiFactory factory)
{
    private const string Tenant = "mnc";
    private static string User(string login) => $"{login}@mnc-hcm.example";

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return r.StatusCode == HttpStatusCode.NoContent ? default : await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage r)
    {
        Assert.False(r.IsSuccessStatusCode, $"expected a failure from {r.RequestMessage?.RequestUri}");
        var body = await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
        return body.TryGetProperty("code", out var c) ? c.GetString() : body.ToString();
    }

    private static async Task<(Guid GroupId, Dictionary<string, JsonElement> Members)> GroupAsync(HttpClient admin, string code)
    {
        var groups = await Json(await admin.GetAsync("/api/v1/security/groups"));
        var id = groups.EnumerateArray().Single(g => g.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
        var detail = await Json(await admin.GetAsync($"/api/v1/security/groups/{id}"));
        return (id, detail.GetProperty("members").EnumerateArray().ToDictionary(m => m.GetProperty("email").GetString()!, m => m));
    }

    private static Task<HttpResponseMessage> SetMemberAsync(HttpClient admin, Guid groupId, Guid userId, string scope, string? value) =>
        admin.PostAsJsonAsync($"/api/v1/security/groups/{groupId}/members", new { groupId, add = new[] { new { userId, scope, scopeValue = value } }, remove = Array.Empty<Guid>() });

    private static Task<HttpResponseMessage> RemoveMemberAsync(HttpClient admin, Guid groupId, Guid userId) =>
        admin.PostAsJsonAsync($"/api/v1/security/groups/{groupId}/members", new { groupId, add = Array.Empty<object>(), remove = new[] { userId } });

    private static async Task<HashSet<string>> CountriesSeenAsync(HttpClient client)
    {
        var page = await Json(await client.GetAsync("/api/v1/employees?pageSize=500"));
        return page.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("countryCode").GetString()!).ToHashSet();
    }

    private static async Task<Dictionary<string, Guid>> EntitiesAsync(HttpClient client) =>
        (await Json(await client.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray()
            .ToDictionary(e => e.GetProperty("countryCode").GetString()!, e => e.GetProperty("id").GetGuid());

    [Fact]
    public async Task Country_hr_changes_setup_only_for_their_own_entities()
    {
        var hr = await factory.SignInAsync(Tenant, User("in.hr"));
        var entities = await EntitiesAsync(hr);

        // Grades apply to the whole company.
        var grade = await hr.PostAsJsonAsync("/api/v1/organization/grades", new { code = "G-IN-T", name = "Test grade", level = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, grade.StatusCode);

        var foreign = await hr.PostAsJsonAsync("/api/v1/organization/branches", new { legalEntityId = entities["AE"], code = "T-AE", name = "Test", timeZone = "Asia/Dubai" });
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);

        var own = (await Json(await hr.PostAsJsonAsync("/api/v1/organization/branches", new { legalEntityId = entities["IN"], code = "T-IN", name = "Test", timeZone = "Asia/Kolkata" }))).GetGuid();
        await Json(await hr.DeleteAsync($"/api/v1/organization/Branch/{own}"));
    }

    [Fact]
    public async Task Payroll_access_limited_to_a_legal_entity_covers_only_its_runs()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var entities = await EntitiesAsync(admin);
        var (payrollGroup, members) = await GroupAsync(admin, "PAYROLL");
        var (_, hrMembers) = await GroupAsync(admin, "HR");
        var inHr = hrMembers[User("in.hr")].GetProperty("userId").GetGuid();
        Assert.False(members.ContainsKey(User("in.hr")));

        await Json(await SetMemberAsync(admin, payrollGroup, inHr, "LegalEntity", entities["IN"].ToString()));
        try
        {
            var aeRun = (await Json(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = entities["AE"], year = 2031, month = 1, runType = "Regular" }))).GetString();
            var hr = await factory.SignInAsync(Tenant, User("in.hr"));

            Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = entities["AE"], year = 2031, month = 2, runType = "Regular" })).StatusCode);
            var inRun = (await Json(await hr.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = entities["IN"], year = 2031, month = 1, runType = "Regular" }))).GetString();

            var runs = await Json(await hr.GetAsync("/api/v1/payroll/runs"));
            Assert.NotEmpty(runs.EnumerateArray());
            Assert.All(runs.EnumerateArray(), r => Assert.Equal(entities["IN"], r.GetProperty("legalEntityId").GetGuid()));

            Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"/api/v1/payroll/runs/{aeRun}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync($"/api/v1/payroll/runs/{aeRun}/calculate", new { employeeIds = (Guid[]?)null })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"/api/v1/payroll/runs/{aeRun}/bank-file")).StatusCode);
            await Json(await hr.GetAsync($"/api/v1/payroll/runs/{inRun}"));

            await Json(await hr.PostAsJsonAsync($"/api/v1/payroll/runs/{inRun}/cancel", new { }));
            await Json(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{aeRun}/cancel", new { }));
        }
        finally
        {
            await Json(await RemoveMemberAsync(admin, payrollGroup, inHr));
        }
    }

    [Fact]
    public async Task Region_and_multiple_country_scopes_reach_exactly_those_countries()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var (hrGroup, members) = await GroupAsync(admin, "HR");
        var ukHr = members[User("uk.hr")].GetProperty("userId").GetGuid();
        try
        {
            await Json(await SetMemberAsync(admin, hrGroup, ukHr, "Region", "GCC"));
            var seen = await CountriesSeenAsync(await factory.SignInAsync(Tenant, User("uk.hr")));
            Assert.Contains("AE", seen);
            Assert.Contains("SA", seen);
            Assert.Subset(new HashSet<string> { "AE", "SA", "GB" }, seen); // GB: the member's own record

            await Json(await SetMemberAsync(admin, hrGroup, ukHr, "Country", "IN, SG"));
            seen = await CountriesSeenAsync(await factory.SignInAsync(Tenant, User("uk.hr")));
            Assert.Contains("IN", seen);
            Assert.Contains("SG", seen);
            Assert.Subset(new HashSet<string> { "IN", "SG", "GB" }, seen);

            Assert.Equal("scope_value", await ErrorCode(await SetMemberAsync(admin, hrGroup, ukHr, "Region", "NOWHERE")));
        }
        finally
        {
            await Json(await SetMemberAsync(admin, hrGroup, ukHr, "Country", "GB"));
        }
    }

    [Fact]
    public async Task Managers_keep_team_access_without_the_line_manager_group_and_userless_scopes_are_refused()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var (managerGroup, members) = await GroupAsync(admin, "MANAGER");
        var ukManager = members[User("uk.manager")].GetProperty("userId").GetGuid();
        var manager = await factory.SignInAsync(Tenant, User("uk.manager"));
        var me = (await Json(await manager.GetAsync("/api/v1/me"))).GetProperty("employeeId").GetGuid();
        var team = (await Json(await admin.GetAsync($"/api/v1/employees?managerId={me}&pageSize=50"))).GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(team);
        var report = team[0].GetProperty("id").GetGuid();

        await Json(await RemoveMemberAsync(admin, managerGroup, ukManager));
        try
        {
            manager = await factory.SignInAsync(Tenant, User("uk.manager"));
            await Json(await manager.GetAsync($"/api/v1/employees/{report}"));
        }
        finally
        {
            await Json(await SetMemberAsync(admin, managerGroup, ukManager, "Team", null));
        }

        // The administrator has no employee record: a team scope would give them nothing.
        var (_, hrMembers) = await GroupAsync(admin, "HR");
        var adminUser = hrMembers[User("admin")].GetProperty("userId").GetGuid();
        Assert.Equal("scope_needs_employee", await ErrorCode(await SetMemberAsync(admin, managerGroup, adminUser, "Team", null)));
        Assert.Equal("scope_needs_employee", await ErrorCode(await SetMemberAsync(admin, managerGroup, adminUser, "Department", null)));
    }

    /// <summary>An e-mail address proves nothing: any organization's admin can create a user with somebody else's.</summary>
    [Fact]
    public async Task An_account_with_the_same_email_elsewhere_gives_no_way_in_without_its_password()
    {
        var mnc = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var target = (await mnc.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me")).GetProperty("tenantId").GetGuid();
        var demo = await factory.SignInAsync();
        const string password = "Imposter@Workive2026";
        (await demo.PostAsJsonAsync("/api/v1/security/users", new { email = "admin@mnc-hcm.example", displayName = "Imposter", culture = "en", isTenantAdmin = false, groupIds = Array.Empty<Guid>(), password })).EnsureSuccessStatusCode();
        var imposter = await factory.SignInAsync(email: "admin@mnc-hcm.example", password: password);
        var response = await imposter.PostAsync($"/api/v1/auth/switch-tenant/{target}", null);
        Assert.DoesNotContain("accessToken", await response.Content.ReadAsStringAsync());
        await Assert.ThrowsAsync<HttpRequestException>(() => factory.SignInAsync("mnc", "admin@mnc-hcm.example", password));
    }
}
