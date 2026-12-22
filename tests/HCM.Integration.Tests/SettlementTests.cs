using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Gratuity advances, recurring adjustments and the final settlement statement.</summary>
[Collection(ApiCollection.Name)]
public class SettlementTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        var text = await r.Content.ReadAsStringAsync();
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement;
    }

    [Fact]
    public async Task Advance_recurring_adjustments_and_settlement_statement()
    {
        var admin = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var ae = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray()
            .Single(e => e.GetProperty("countryCode").GetString() == "AE").GetProperty("id").GetGuid();
        var people = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=200&legalEntityId={ae}&sort=hireDate"))).GetProperty("items").EnumerateArray()
            .Where(e => e.GetProperty("status").GetString() == "Active").ToList();
        var saver = people[0].GetProperty("id").GetGuid();
        var leaver = people[1].GetProperty("id").GetGuid();

        // Gratuity advance: limited to the accrued award, and the award is reduced by it.
        decimal Award(JsonElement e) => e.GetProperty("amount").GetDecimal();
        var before = Award(await Json(await admin.GetAsync($"/api/v1/employees/{saver}/end-of-service?asOf=2031-01-31&terminationType=Termination")));
        Assert.True(before > 500);
        var paid = await Json(await admin.PostAsJsonAsync("/api/v1/payroll/gratuity-advances", new { employeeId = saver, year = 2031, month = 1, amount = 500, reason = "Housing deposit" }));
        Assert.Equal(before - 500, paid.GetProperty("remaining").GetDecimal());
        Assert.Equal(before - 500, Award(await Json(await admin.GetAsync($"/api/v1/employees/{saver}/end-of-service?asOf=2031-01-31&terminationType=Termination"))));
        var tooMuch = await admin.PostAsJsonAsync("/api/v1/payroll/gratuity-advances", new { employeeId = saver, year = 2031, month = 1, amount = before * 10, reason = "Too much" });
        Assert.False(tooMuch.IsSuccessStatusCode);
        Assert.Contains("advance_exceeds_accrued", await tooMuch.Content.ReadAsStringAsync());
        var jan = await Json(await admin.GetAsync("/api/v1/payroll/adjustments?year=2031&month=1"));
        Assert.Contains(jan.EnumerateArray(), a => a.GetProperty("componentCode").GetString() == "GRATUITY_ADV" && a.GetProperty("amount").GetDecimal() == 500);

        // A deduction recovered over three months, across a year end.
        await Json(await admin.PostAsJsonAsync("/api/v1/payroll/adjustments", new
        {
            employeeId = saver, year = 2031, month = 11, componentCode = "BONUS", amount = -300, reason = "Recovery", isRetro = false, months = 3
        }));
        foreach (var (y, m, n) in new[] { (2031, 11, 1), (2031, 12, 2), (2032, 1, 3) })
        {
            var list = await Json(await admin.GetAsync($"/api/v1/payroll/adjustments?year={y}&month={m}"));
            Assert.Contains(list.EnumerateArray(), a => a.GetProperty("reason").GetString() == $"Recovery ({n}/3)");
        }

        // Final settlement statement for a leaver.
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{leaver}/separation", new
        {
            employeeId = leaver, type = "Termination", noticeDate = "2030-12-01", lastWorkingDate = "2030-12-31", reason = "Role made redundant"
        }));
        var runId = (await Json(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new
        {
            legalEntityId = ae, year = 2030, month = 12, runType = "FinalSettlement", periodStart = "2030-12-01", periodEnd = "2030-12-31", notes = "Final settlement"
        }))).GetGuid();
        await Json(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { runId, employeeIds = new[] { leaver } }));
        var pdf = await admin.GetAsync($"/api/v1/payroll/runs/{runId}/settlement/{leaver}/pdf");
        Assert.True(pdf.IsSuccessStatusCode, await pdf.Content.ReadAsStringAsync());
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.True((await pdf.Content.ReadAsByteArrayAsync()).Length > 1000);
    }
}
