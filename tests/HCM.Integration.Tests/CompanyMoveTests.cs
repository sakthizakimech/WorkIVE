using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Inter-company transfer (pay split, settlement by the old company) and rehire.</summary>
[Collection(ApiCollection.Name)]
public class CompanyMoveTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {text}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement;
    }

    private async Task<(HttpClient Admin, Dictionary<string, Guid> Companies)> SetUp()
    {
        var admin = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var companies = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray()
            .ToDictionary(e => e.GetProperty("countryCode").GetString()!, e => e.GetProperty("id").GetGuid());
        return (admin, companies);
    }

    private static async Task<Guid> Department(HttpClient admin, Guid company) =>
        (await Json(await admin.GetAsync($"/api/v1/organization/departments?legalEntityId={company}"))).EnumerateArray().First().GetProperty("id").GetGuid();

    private static async Task<JsonElement> Payslip(HttpClient admin, Guid company, Guid employee, int year, int month)
    {
        var runId = (await Json(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = company, year, month, runType = "OffCycle", notes = "Transfer test" }))).GetGuid();
        await Json(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { runId, employeeIds = new[] { employee } }));
        var row = (await Json(await admin.GetAsync($"/api/v1/payroll/runs/{runId}/payslips?pageSize=50"))).GetProperty("items").EnumerateArray()
            .Single(p => p.GetProperty("employeeId").GetGuid() == employee);
        return await Json(await admin.GetAsync($"/api/v1/payroll/payslips/{row.GetProperty("id").GetGuid()}"));
    }

    [Fact]
    public async Task Transfer_splits_the_month_and_the_old_company_settles_gratuity()
    {
        var (admin, companies) = await SetUp();
        var people = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=200&legalEntityId={companies["AE"]}&sort=hireDate"))).GetProperty("items").EnumerateArray()
            .Where(e => e.GetProperty("status").GetString() == "Active").ToList();
        var mover = people[3].GetProperty("id").GetGuid();
        var oldNumber = people[3].GetProperty("employeeNumber").GetString();

        var result = await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{mover}/company-transfer", new
        {
            employeeId = mover, legalEntityId = companies["SA"], effectiveDate = "2033-05-16", mode = "SettleAndRestart", leaveHandling = "Carry",
            departmentId = await Department(admin, companies["SA"]), jobTitle = "Regional analyst", newEmployeeNumber = $"SA-T{Random.Shared.Next(10000, 99999)}",
            contractType = "Limited", contractEndDate = "2035-05-15", currency = "SAR", salary = new[] { new { componentCode = "BASIC", amount = 20000 } }, notes = "Group move"
        }));
        Assert.True(result.GetProperty("settledGratuity").GetDecimal() > 0);
        Assert.Equal(oldNumber, result.GetProperty("previousEmployeeNumber").GetString());
        Assert.Single((await Json(await admin.GetAsync($"/api/v1/employees/{mover}/company-transfers"))).EnumerateArray());
        // The same person cannot be moved again while the first move is pending.
        Assert.False((await admin.PostAsJsonAsync($"/api/v1/employees/{mover}/company-transfer", new
        {
            employeeId = mover, legalEntityId = companies["SA"], effectiveDate = "2033-07-01", mode = "ContinuousService", leaveHandling = "Carry",
            departmentId = await Department(admin, companies["SA"]), jobTitle = "x"
        })).IsSuccessStatusCode);

        // Each company pays its own days of May; only the old company pays the settled gratuity.
        var oldSlip = await Payslip(admin, companies["AE"], mover, 2033, 5);
        var newSlip = await Payslip(admin, companies["SA"], mover, 2033, 5);
        Assert.Equal(15m, oldSlip.GetProperty("paidDays").GetDecimal());
        Assert.Equal(16m, newSlip.GetProperty("paidDays").GetDecimal());
        Assert.Contains(oldSlip.GetProperty("lines").EnumerateArray(), l => l.GetProperty("code").GetString() == "GRATUITY_SETTLE");
        Assert.DoesNotContain(newSlip.GetProperty("lines").EnumerateArray(), l => l.GetProperty("code").GetString() == "GRATUITY_SETTLE");
        // The new company's half of the month is paid on the new salary only: 20,000 × 16 / 31.
        var basic = newSlip.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("code").GetString() == "BASIC").GetProperty("amount").GetDecimal();
        Assert.Equal(Math.Round(20000m * 16 / 31, 2), basic);

        // Service for gratuity restarts on the transfer date.
        var eos = await Json(await admin.GetAsync($"/api/v1/employees/{mover}/end-of-service?asOf=2033-12-31&terminationType=Termination"));
        Assert.True(eos.GetProperty("serviceYears").GetDecimal() < 1);
    }

    [Fact]
    public async Task A_former_employee_can_be_rehired_with_continuous_service()
    {
        var (admin, companies) = await SetUp();
        var person = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=200&legalEntityId={companies["IN"]}&sort=hireDate"))).GetProperty("items").EnumerateArray()
            .Where(e => e.GetProperty("status").GetString() == "Active").ElementAt(2);
        var id = person.GetProperty("id").GetGuid();
        var firstHire = person.GetProperty("hireDate").GetString();

        // Not yet a former employee.
        var early = new
        {
            employeeId = id, hireDate = "2027-02-01", employmentType = "FullTime", legalEntityId = companies["IN"], departmentId = await Department(admin, companies["IN"]),
            jobTitle = "Returning engineer", probationMonths = 3, contractType = "Unlimited", noticePeriodDays = 30, weeklyHours = 40, currency = "INR",
            salary = new[] { new { componentCode = "BASIC", amount = 90000 } }, continuousService = true
        };
        Assert.False((await admin.PostAsJsonAsync($"/api/v1/employees/{id}/rehire", early)).IsSuccessStatusCode);

        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{id}/separation", new { employeeId = id, type = "Resignation", noticeDate = "2026-10-01", lastWorkingDate = "2026-10-31", reason = "Further study" }));
        var detail = await Json(await admin.GetAsync($"/api/v1/employees/{id}"));
        foreach (var item in detail.GetProperty("checklist").EnumerateArray().Where(i => i.GetProperty("kind").GetString() == "Offboarding"))
            await admin.PutAsJsonAsync($"/api/v1/employees/{id}/checklist/{item.GetProperty("id").GetGuid()}", new { employeeId = id, itemId = item.GetProperty("id").GetGuid(), completed = true });
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{id}/separation/complete", new { employeeId = id }));
        Assert.Equal("Terminated", (await Json(await admin.GetAsync($"/api/v1/employees/{id}"))).GetProperty("status").GetString());

        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{id}/rehire", early));
        var back = await Json(await admin.GetAsync($"/api/v1/employees/{id}"));
        Assert.Equal("Probation", back.GetProperty("status").GetString());
        Assert.Equal("2027-02-01", back.GetProperty("hireDate").GetString());
        Assert.Equal("Returning engineer", back.GetProperty("jobTitle").GetString());
        Assert.False(back.TryGetProperty("lastWorkingDate", out var lwd) && lwd.ValueKind != JsonValueKind.Null);
        // Continuous service: gratuity counts from the first hire date.
        var eos = await Json(await admin.GetAsync($"/api/v1/employees/{id}/end-of-service?asOf=2027-12-31&terminationType=Termination"));
        var years = (new DateOnly(2027, 12, 31).DayNumber - DateOnly.Parse(firstHire!).DayNumber + 1) / 365m;
        Assert.True(eos.GetProperty("serviceYears").GetDecimal() > years - 0.2m);
    }
}
