using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Roles in a second company: host access, FTE limits, host-paid salary split, recharges and FTE by company.</summary>
[Collection(ApiCollection.Name)]
public class SecondaryAssignmentTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {text}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement;
    }

    private static async Task<JsonElement> Payslip(HttpClient admin, Guid company, Guid employee, int year, int month)
    {
        var runId = (await Json(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = company, year, month, runType = "OffCycle", notes = "Assignment test" }))).GetGuid();
        await Json(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { runId, employeeIds = new[] { employee } }));
        var row = (await Json(await admin.GetAsync($"/api/v1/payroll/runs/{runId}/payslips?pageSize=50"))).GetProperty("items").EnumerateArray()
            .Single(p => p.GetProperty("employeeId").GetGuid() == employee);
        return await Json(await admin.GetAsync($"/api/v1/payroll/payslips/{row.GetProperty("id").GetGuid()}"));
    }

    private static decimal Line(JsonElement slip, string code) =>
        slip.GetProperty("lines").EnumerateArray().Where(l => l.GetProperty("code").GetString() == code).Sum(l => l.GetProperty("amount").GetDecimal());

    [Fact]
    public async Task A_second_company_role_gives_host_access_and_splits_pay_by_fte()
    {
        var admin = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var companies = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray()
            .ToDictionary(e => e.GetProperty("countryCode").GetString()!, e => e.GetProperty("id").GetGuid());
        var uae = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=200&legalEntityId={companies["AE"]}&sort=hireDate"))).GetProperty("items").EnumerateArray()
            .Where(e => e.GetProperty("status").GetString() == "Active").ToList();
        var person = uae[^2].GetProperty("id").GetGuid();
        var seconded = uae[^3].GetProperty("id").GetGuid();
        var hostManagerClient = await factory.SignInAsync("mnc", "sa.manager@mnc-hcm.example");
        var hostManager = (await Json(await hostManagerClient.GetAsync("/api/v1/me"))).GetProperty("employeeId").GetGuid();
        var saDept = (await Json(await admin.GetAsync($"/api/v1/organization/departments?legalEntityId={companies["SA"]}"))).EnumerateArray().First().GetProperty("id").GetGuid();

        // Before the assignment the Saudi manager cannot open the UAE employee.
        Assert.False((await hostManagerClient.GetAsync($"/api/v1/employees/{person}")).IsSuccessStatusCode);

        var assignmentId = (await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{person}/secondary-assignments", new
        {
            employeeId = person, legalEntityId = companies["SA"], departmentId = saDept, managerId = hostManager, jobTitle = "KSA sales support", kind = "Concurrent",
            startDate = "2026-01-01", fte = 0.4m, rechargePercent = 0, paidByHost = true
        }))).GetGuid();

        // The host manager now sees them in their team, and the host company's list includes them.
        await Json(await hostManagerClient.GetAsync($"/api/v1/employees/{person}"));
        var saList = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=500&legalEntityId={companies["SA"]}"))).GetProperty("items").EnumerateArray();
        Assert.Contains(saList, e => e.GetProperty("id").GetGuid() == person);

        // Assignments cannot add up to more than a full-time role, nor be in the home company.
        var tooMuch = await admin.PostAsJsonAsync($"/api/v1/employees/{person}/secondary-assignments", new
        {
            employeeId = person, legalEntityId = companies["GB"], jobTitle = "Too much", kind = "Concurrent", startDate = "2026-06-01", fte = 0.7m, rechargePercent = 0, paidByHost = false
        });
        Assert.False(tooMuch.IsSuccessStatusCode);
        Assert.False((await admin.PostAsJsonAsync($"/api/v1/employees/{person}/secondary-assignments", new
        {
            employeeId = person, legalEntityId = companies["AE"], jobTitle = "Home", kind = "Concurrent", startDate = "2026-06-01", fte = 0.2m, rechargePercent = 0, paidByHost = false
        })).IsSuccessStatusCode);

        // Home pays 60 % of the salary, the host 40 %.
        var home = await Payslip(admin, companies["AE"], person, 2034, 3);
        var host = await Payslip(admin, companies["SA"], person, 2034, 3);
        var homeBasic = Line(home, "BASIC");
        var hostBasic = Line(host, "BASIC");
        Assert.True(homeBasic > 0 && hostBasic > 0);
        Assert.InRange(hostBasic / homeBasic, 0.66m, 0.67m);

        // A full-time secondment paid by the home company, half recharged to the UK company.
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{seconded}/secondary-assignments", new
        {
            employeeId = seconded, legalEntityId = companies["GB"], jobTitle = "Secondee – London", kind = "Secondment", startDate = "2034-01-01", endDate = "2034-12-31",
            fte = 1m, rechargePercent = 50m, paidByHost = false
        }));
        var slip = await Payslip(admin, companies["AE"], seconded, 2034, 2);
        var cost = slip.GetProperty("grossEarnings").GetDecimal() + slip.GetProperty("employerContributions").GetDecimal();
        var recharges = (await Json(await admin.GetAsync($"/api/v1/payroll/recharges?year=2034&month=2"))).EnumerateArray().ToList();
        var line = recharges.Single(r => r.GetProperty("employeeId").GetGuid() == seconded);
        Assert.Equal(Math.Round(cost * 0.5m, 2), line.GetProperty("recharge").GetDecimal());
        Assert.Equal(companies["AE"], line.GetProperty("homeLegalEntityId").GetGuid());
        Assert.DoesNotContain(recharges, r => r.GetProperty("employeeId").GetGuid() == person);
        Assert.True((await admin.GetAsync("/api/v1/payroll/recharges/export?year=2034&month=2")).IsSuccessStatusCode);

        // FTE by company: the secondee counts in the UK's assigned-in FTE and nothing at home.
        var fte = (await Json(await admin.GetAsync("/api/v1/employees/fte-by-company?asOf=2034-02-15"))).EnumerateArray().ToList();
        Assert.True(fte.Single(f => f.GetProperty("legalEntityId").GetGuid() == companies["GB"]).GetProperty("assignedInFte").GetDecimal() >= 1m);
        Assert.True(fte.Single(f => f.GetProperty("legalEntityId").GetGuid() == companies["SA"]).GetProperty("assignedIn").GetInt32() >= 1);

        // Ending the assignment takes the employee out of the host manager's reach again.
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{person}/secondary-assignments/{assignmentId}/end", new { employeeId = person, assignmentId, endDate = "2026-02-28" }));
        Assert.False((await hostManagerClient.GetAsync($"/api/v1/employees/{person}")).IsSuccessStatusCode);
        var listed = (await Json(await admin.GetAsync($"/api/v1/employees/secondary-assignments?employeeId={person}"))).EnumerateArray().Single();
        Assert.False(listed.GetProperty("isActive").GetBoolean());
    }
}
