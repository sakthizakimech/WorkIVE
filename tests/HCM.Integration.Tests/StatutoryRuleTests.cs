using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Dated statutory parameter sets per country and company.</summary>
[Collection(ApiCollection.Name)]
public class StatutoryRuleTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {text}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement;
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
        // The shipped defaults leave the rate to the rule (by registration date); the dated set pins it from 2030.
        Assert.False((await At("2029-12-31")).TryGetProperty("employeePensionRate", out _));
        Assert.Equal(0.12m, (await At("2030-03-01", ae)).GetProperty("employeePensionRate").GetDecimal());
        Assert.False((await At("2030-03-01", ae)).TryGetProperty("pensionSalaryCap", out _));
        var july = await At("2030-07-01", ae);
        Assert.Equal(60000m, july.GetProperty("pensionSalaryCap").GetDecimal());
        Assert.Equal(0.12m, july.GetProperty("employeePensionRate").GetDecimal());

        var list = (await Json(await admin.GetAsync("/api/v1/payroll/statutory-rules?countryCode=AE"))).EnumerateArray().ToList();
        Assert.Equal(2, list.Count(s => s.GetProperty("effectiveFrom").GetString()!.StartsWith("2030")));
    }

    [Fact]
    public async Task Statutory_details_are_saved_and_used_by_the_singapore_rule()
    {
        var admin = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var sg = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray().Single(e => e.GetProperty("countryCode").GetString() == "SG").GetProperty("id").GetGuid();
        var person = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=50&legalEntityId={sg}"))).GetProperty("items").EnumerateArray()
            .First(e => e.GetProperty("status").GetString() == "Active").GetProperty("id").GetGuid();
        await Json(await admin.PutAsJsonAsync($"/api/v1/payroll/statutory-details/{person}", new { employeeId = person, pensionRegistrationDate = "2019-05-01", sgShgFund = "Cdac", sgPassType = "SPass" }));
        var details = await Json(await admin.GetAsync($"/api/v1/payroll/statutory-details/{person}"));
        Assert.Equal("Cdac", details.GetProperty("sgShgFund").GetString());
        Assert.Equal("2019-05-01", details.GetProperty("pensionRegistrationDate").GetString());

        var runId = (await Json(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = sg, year = 2034, month = 6, runType = "OffCycle", notes = "SHG test" }))).GetGuid();
        await Json(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { runId, employeeIds = new[] { person } }));
        var row = (await Json(await admin.GetAsync($"/api/v1/payroll/runs/{runId}/payslips?pageSize=50"))).GetProperty("items").EnumerateArray().Single();
        var slip = await Json(await admin.GetAsync($"/api/v1/payroll/payslips/{row.GetProperty("id").GetGuid()}"));
        var codes = slip.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("code").GetString()).ToList();
        Assert.Contains("SHG_CDAC", codes);
        Assert.Contains("FWL_ER", codes);
    }
}
