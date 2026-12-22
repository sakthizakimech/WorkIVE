using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>The top-bar company switcher narrows lists to one company without changing what a user may open or change.</summary>
[Collection(ApiCollection.Name)]
public class CompanySwitcherTests(ApiFactory factory)
{
    private const string Tenant = "mnc";
    private static string User(string login) => $"{login}@mnc-hcm.example";

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    [Fact]
    public async Task Picked_company_narrows_lists_but_not_access()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var companies = (await Json(await admin.GetAsync("/api/v1/me/companies"))).EnumerateArray().ToList();
        Assert.Equal(6, companies.Count);
        // The holding company comes first; its subsidiaries sit one level below it.
        Assert.Equal("AE", companies[0].GetProperty("countryCode").GetString());
        Assert.All(companies.Skip(1), c => Assert.Equal(1, c.GetProperty("depth").GetInt32()));

        var india = companies.Single(c => c.GetProperty("countryCode").GetString() == "IN").GetProperty("id").GetGuid();
        var uk = companies.Single(c => c.GetProperty("countryCode").GetString() == "GB").GetProperty("id").GetGuid();
        var ukPerson = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=1&legalEntityId={uk}"))).GetProperty("items")[0].GetProperty("id").GetGuid();
        var allCount = (await Json(await admin.GetAsync("/api/v1/employees?pageSize=1"))).GetProperty("total").GetInt32();

        admin.DefaultRequestHeaders.Add("X-Legal-Entity", india.ToString());
        var list = await Json(await admin.GetAsync("/api/v1/employees?pageSize=200"));
        Assert.InRange(list.GetProperty("total").GetInt32(), 1, allCount - 1);
        Assert.All(list.GetProperty("items").EnumerateArray(), e => Assert.Equal("IN", e.GetProperty("countryCode").GetString()));
        // A record outside the picked company still opens (a link, an approval).
        await Json(await admin.GetAsync($"/api/v1/employees/{ukPerson}"));

        // Picking the holding company covers every subsidiary.
        admin.DefaultRequestHeaders.Remove("X-Legal-Entity");
        admin.DefaultRequestHeaders.Add("X-Legal-Entity", companies[0].GetProperty("id").GetString());
        Assert.Equal(allCount, (await Json(await admin.GetAsync("/api/v1/employees?pageSize=1"))).GetProperty("total").GetInt32());

        // A country HR user is offered only their own company.
        var hr = await factory.SignInAsync(Tenant, User("in.hr"));
        var theirs = (await Json(await hr.GetAsync("/api/v1/me/companies"))).EnumerateArray().ToList();
        Assert.Equal(india, Assert.Single(theirs).GetProperty("id").GetGuid());
    }
}
