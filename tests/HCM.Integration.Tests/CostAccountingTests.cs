using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Cost allocation splits, per-entity GL accounts and dimension columns in the payroll journal.</summary>
[Collection(ApiCollection.Name)]
public class CostAccountingTests(ApiFactory factory)
{
    private const string Tenant = "mnc";
    private static string User(string login) => $"{login}@mnc-hcm.example";

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return r.StatusCode == HttpStatusCode.NoContent ? default : await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    [Fact]
    public async Task Journal_splits_cost_by_allocation_and_uses_entity_accounts_and_dimensions()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var payroll = await factory.SignInAsync(Tenant, User("payroll"));
        var india = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray().Single(e => e.GetProperty("countryCode").GetString() == "IN");
        var indiaId = india.GetProperty("id").GetGuid();
        var indiaCode = india.GetProperty("code").GetString();

        var product = (await Json(await admin.PostAsJsonAsync("/api/v1/organization/cost-centers", new { code = "IN-PRD-T", name = "Product", legalEntityId = indiaId }))).GetGuid();
        var services = (await Json(await admin.PostAsJsonAsync("/api/v1/organization/cost-centers", new { code = "IN-SVC-T", name = "Services", legalEntityId = indiaId }))).GetGuid();
        var bu = (await Json(await admin.GetAsync("/api/v1/organization/dimensions"))).EnumerateArray().Single(d => d.GetProperty("code").GetString() == "BU");
        var commercial = bu.GetProperty("values").EnumerateArray().Single(v => v.GetProperty("code").GetString() == "COMM").GetProperty("id").GetGuid();

        var employee = (await Json(await admin.GetAsync($"/api/v1/employees?legalEntityId={indiaId}&pageSize=1"))).GetProperty("items")[0].GetProperty("id").GetGuid();

        // Splits must add up to 100%.
        var bad = await payroll.PostAsJsonAsync($"/api/v1/payroll/cost-allocations/{employee}", new
        {
            employeeId = employee, effectiveFrom = "2032-01-01", splits = new[] { new { costCenterId = product, percent = 60m }, new { costCenterId = services, percent = 30m } }
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);

        await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/cost-allocations/{employee}", new
        {
            employeeId = employee, effectiveFrom = "2032-01-01",
            splits = new object[] { new { costCenterId = product, percent = 60m }, new { costCenterId = services, percent = 40m, dimensionValues = new[] { commercial } } }
        }));
        Assert.Single((await Json(await payroll.GetAsync($"/api/v1/payroll/cost-allocations/{employee}"))).EnumerateArray());

        await Json(await payroll.PostAsJsonAsync("/api/v1/payroll/gl-mappings", new { legalEntityId = indiaId, componentCode = "BASIC", kind = "Expense", account = "6100-IN" }));
        await Json(await payroll.PostAsJsonAsync("/api/v1/payroll/gl-mappings", new { legalEntityId = indiaId, kind = "NetPayable", account = "2100-IN" }));

        var runId = (await Json(await payroll.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = indiaId, year = 2032, month = 1, runType = "Regular" }))).GetString();
        await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { employeeIds = (Guid[]?)null }));

        var csv = Encoding.UTF8.GetString(await (await payroll.GetAsync($"/api/v1/payroll/runs/{runId}/journal")).Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF');
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split(',')).ToList();
        var header = lines[0].ToList();
        int Col(string name) => header.IndexOf(name);
        Assert.Contains("BU", header);
        Assert.Contains("Legal entity", header);
        var rows = lines.Skip(1).ToList();
        decimal Amount(string[] r, string col) => decimal.Parse(r[Col(col)], CultureInfo.InvariantCulture);

        Assert.All(rows, r => Assert.Equal(indiaCode, r[Col("Legal entity")]));
        Assert.Equal(rows.Sum(r => Amount(r, "Debit")), rows.Sum(r => Amount(r, "Credit")));
        Assert.Contains(rows, r => r[Col("Account")] == "2100-IN" && r[Col("Description")] == "Net salaries payable");

        var productBasic = rows.Single(r => r[Col("Cost center")] == "IN-PRD-T" && r[Col("Description")] == "BASIC");
        var servicesBasic = rows.Single(r => r[Col("Cost center")] == "IN-SVC-T" && r[Col("Description")] == "BASIC");
        Assert.Equal("6100-IN", productBasic[Col("Account")]);
        Assert.Equal("200", servicesBasic[Col("BU")]); // Commercial's external code overrides the employee's own unit
        var total = Amount(productBasic, "Debit") + Amount(servicesBasic, "Debit");
        Assert.Equal(Math.Round(total * 0.6m, 2), Amount(productBasic, "Debit"));

        await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/cancel", new { }));
        var cleared = await payroll.PostAsJsonAsync($"/api/v1/payroll/cost-allocations/{employee}", new { employeeId = employee, effectiveFrom = "2032-01-01", splits = Array.Empty<object>() });
        Assert.True(cleared.IsSuccessStatusCode, await cleared.Content.ReadAsStringAsync());
        Assert.Empty((await Json(await payroll.GetAsync($"/api/v1/payroll/cost-allocations/{employee}"))).EnumerateArray());
    }
}
