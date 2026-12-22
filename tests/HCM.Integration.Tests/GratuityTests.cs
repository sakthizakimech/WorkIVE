using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Company gratuity schemes, opening balances and month-end provisions.</summary>
[Collection(ApiCollection.Name)]
public class GratuityTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    [Fact]
    public async Task Company_scheme_openings_and_provisions()
    {
        var admin = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var sg = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray()
            .Single(e => e.GetProperty("countryCode").GetString() == "SG").GetProperty("id").GetGuid();
        var person = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=200&legalEntityId={sg}"))).GetProperty("items").EnumerateArray()
            .First(e => e.GetProperty("status").GetString() == "Active");
        var id = person.GetProperty("id").GetGuid();
        async Task<JsonElement> Estimate() => await Json(await admin.GetAsync($"/api/v1/employees/{id}/end-of-service?asOf=2026-11-30&terminationType=Termination"));

        var rule = (await Json(await admin.PostAsJsonAsync("/api/v1/payroll/gratuity-rules", new
        {
            code = "SG-PLAN", name = "Singapore company plan", countryCode = "SG", legalEntityId = sg, effectiveFrom = "2020-01-01", dayBasis = "Month30",
            minServiceYears = 0, slabs = new[] { new { fromYears = 0, daysPerYear = 15 } }, resignationFactors = Array.Empty<object>()
        }))).GetGuid();
        try
        {
            var withScheme = await Estimate();
            Assert.StartsWith("SG-PLAN", withScheme.GetProperty("breakdown").GetString());
            var award = withScheme.GetProperty("amount").GetDecimal();
            Assert.True(award > 0);

            await Json(await admin.PostAsJsonAsync("/api/v1/payroll/gratuity-openings", new { employeeId = id, asOfDate = "2026-09-30", accruedAmount = 50, alreadyPaid = 100 }));
            Assert.Equal(award - 100, (await Estimate()).GetProperty("amount").GetDecimal());
            var openings = await Json(await admin.GetAsync("/api/v1/payroll/gratuity-openings"));
            Assert.Contains(openings.EnumerateArray(), o => o.GetProperty("employeeId").GetGuid() == id);

            var run = await Json(await admin.PostAsJsonAsync("/api/v1/payroll/provisions/run", new { legalEntityId = sg, year = 2026, month = 10 }));
            Assert.True(run.GetProperty("employees").GetInt32() > 0);
            // Re-running a month replaces its figures.
            await Json(await admin.PostAsJsonAsync("/api/v1/payroll/provisions/run", new { legalEntityId = sg, year = 2026, month = 10 }));
            var rows = (await Json(await admin.GetAsync($"/api/v1/payroll/provisions?legalEntityId={sg}&year=2026&month=10"))).EnumerateArray().ToList();
            Assert.Equal(rows.Count, rows.Select(r => r.GetProperty("employeeId").GetGuid()).Distinct().Count());
            var mine = rows.Single(r => r.GetProperty("employeeId").GetGuid() == id);
            // The first month moves from the opening balance.
            Assert.Equal(mine.GetProperty("gratuityClosing").GetDecimal() - 50, mine.GetProperty("gratuityMovement").GetDecimal());

            await Json(await admin.PostAsJsonAsync("/api/v1/payroll/provisions/run", new { legalEntityId = sg, year = 2026, month = 11 }));
            var nov = (await Json(await admin.GetAsync($"/api/v1/payroll/provisions?legalEntityId={sg}&year=2026&month=11"))).EnumerateArray()
                .Single(r => r.GetProperty("employeeId").GetGuid() == id);
            Assert.Equal(nov.GetProperty("gratuityClosing").GetDecimal() - mine.GetProperty("gratuityClosing").GetDecimal(), nov.GetProperty("gratuityMovement").GetDecimal());

            var journal = await admin.GetAsync($"/api/v1/payroll/provisions/export?legalEntityId={sg}&year=2026&month=11&journal=true");
            Assert.True(journal.IsSuccessStatusCode);
            Assert.Contains("2350", await journal.Content.ReadAsStringAsync());
            var sheet = await admin.GetAsync($"/api/v1/payroll/provisions/export?legalEntityId={sg}&year=2026&month=11");
            Assert.True(sheet.IsSuccessStatusCode);
        }
        finally
        {
            await admin.DeleteAsync($"/api/v1/payroll/gratuity-rules/{rule}");
            foreach (var o in (await Json(await admin.GetAsync("/api/v1/payroll/gratuity-openings"))).EnumerateArray().Where(o => o.GetProperty("employeeId").GetGuid() == id))
                await admin.DeleteAsync($"/api/v1/payroll/gratuity-openings/{o.GetProperty("id").GetGuid()}");
        }
    }
}
