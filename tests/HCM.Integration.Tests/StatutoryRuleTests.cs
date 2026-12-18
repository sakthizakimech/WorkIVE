using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Dated statutory parameter sets per country and company.</summary>
[Collection(ApiCollection.Name)]
public class StatutoryRuleTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    [Fact]
    public async Task Dated_sets_apply_from_their_date_and_a_company_set_overrides_its_country()
    {
        var admin = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var entities = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray().ToList();
        var ae = entities.Single(e => e.GetProperty("countryCode").GetString() == "AE").GetProperty("id").GetGuid();
        var sa = entities.Single(e => e.GetProperty("countryCode").GetString() == "SA").GetProperty("id").GetGuid();

        await Json(await admin.PostAsJsonAsync("/api/v1/payroll/statutory-rules", new { countryCode = "AE", effectiveFrom = "2030-01-01", json = """{"employeePensionRate":0.12}""", notes = "Rate rise" }));
        await Json(await admin.PostAsJsonAsync("/api/v1/payroll/statutory-rules", new { countryCode = "AE", legalEntityId = ae, effectiveFrom = "2030-06-01", json = """{"pensionSalaryCap":60000}""" }));
        // A company set must belong to the country.
        var wrong = await admin.PostAsJsonAsync("/api/v1/payroll/statutory-rules", new { countryCode = "AE", legalEntityId = sa, effectiveFrom = "2030-01-01", json = "{}" });
        Assert.False(wrong.IsSuccessStatusCode);

        async Task<JsonElement> At(string date, Guid? le = null)
        {
            var raw = await Json(await admin.GetAsync($"/api/v1/payroll/statutory-rules/resolve?countryCode=AE&date={date}{(le is null ? "" : $"&legalEntityId={le}")}"));
            return JsonDocument.Parse(raw.GetString()!).RootElement;
        }
        Assert.Equal(0.11m, (await At("2029-12-31")).GetProperty("employeePensionRate").GetDecimal());
        Assert.Equal(0.12m, (await At("2030-03-01", ae)).GetProperty("employeePensionRate").GetDecimal());
        Assert.Equal(50000m, (await At("2030-03-01", ae)).GetProperty("pensionSalaryCap").GetDecimal());
        var july = await At("2030-07-01", ae);
        Assert.Equal(60000m, july.GetProperty("pensionSalaryCap").GetDecimal());
        Assert.Equal(0.12m, july.GetProperty("employeePensionRate").GetDecimal());

        var list = (await Json(await admin.GetAsync("/api/v1/payroll/statutory-rules?countryCode=AE"))).EnumerateArray().ToList();
        Assert.Equal(2, list.Count(s => s.GetProperty("effectiveFrom").GetString()!.StartsWith("2030")));
    }
}
