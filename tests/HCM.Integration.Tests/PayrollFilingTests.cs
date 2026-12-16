using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Runs approved payroll for every country of the multinational demo tenant and produces its bank file and statutory returns.</summary>
[Collection(ApiCollection.Name)]
public class PayrollFilingTests(ApiFactory factory)
{
    private const string Tenant = "mnc";
    private static string User(string login) => $"{login}@mnc-hcm.example";

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return r.StatusCode == HttpStatusCode.NoContent ? default : await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    [Fact]
    public async Task Approved_payroll_produces_each_countrys_bank_file_returns_and_year_end_statements()
    {
        var payroll = await factory.SignInAsync(Tenant, User("payroll"));
        var approvers = new List<HttpClient>();
        foreach (var login in new[] { "cfo", "payroll", "admin", "ceo", "chro" }) approvers.Add(await factory.SignInAsync(Tenant, User(login)));
        var entities = await Json(await payroll.GetAsync("/api/v1/organization/legal-entities"));
        var expected = new Dictionary<string, string[]>
        {
            ["AE"] = ["gpssa"], ["SA"] = ["gosi"], ["IN"] = ["epf-ecr", "esi", "pt", "tds"], ["GB"] = ["fps"], ["SG"] = ["cpf"], ["US"] = ["payroll-tax"]
        };

        var expectedYearEnd = new Dictionary<string, string>
        {
            ["AE"] = "salary-certificate", ["SA"] = "salary-certificate", ["IN"] = "form16", ["GB"] = "p60", ["SG"] = "ir8a", ["US"] = "w2"
        };
        Assert.Equal(expected.Count, entities.GetArrayLength());
        foreach (var le in entities.EnumerateArray())
        {
            var country = le.GetProperty("countryCode").GetString()!;
            var created = await payroll.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = le.GetProperty("id").GetGuid(), year = 2030, month = 7, runType = "Regular" });
            var runId = (await Json(created)).GetString();
            await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { employeeIds = (Guid[]?)null }));

            var firstSlip = (await Json(await payroll.GetAsync($"/api/v1/payroll/runs/{runId}/payslips?pageSize=1"))).GetProperty("items")[0].GetProperty("id").GetString();
            var slipPdf = await payroll.GetAsync($"/api/v1/payroll/payslips/{firstSlip}/pdf");
            Assert.True(slipPdf.IsSuccessStatusCode, $"{country} payslip pdf: {await slipPdf.Content.ReadAsStringAsync()}");

            var early = await payroll.GetAsync($"/api/v1/payroll/runs/{runId}/returns/{expected[country][0]}");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, early.StatusCode);

            await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/submit", new { notes = (string?)null }));
            for (var round = 0; round < 6; round++)
            {
                var status = (await Json(await payroll.GetAsync($"/api/v1/payroll/runs/{runId}"))).GetProperty("runStatus").GetString();
                if (status == "Approved") break;
                foreach (var approver in approvers)
                {
                    var inbox = await Json(await approver.GetAsync("/api/v1/workflow/inbox?take=100"));
                    foreach (var item in inbox.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("subjectId").GetString() == runId))
                    {
                        var instanceId = item.GetProperty("instanceId").GetGuid();
                        await Json(await approver.PostAsJsonAsync($"/api/v1/workflow/instances/{instanceId}/decision", new { instanceId, decision = "Approve", comment = "ok" }));
                    }
                }
            }
            Assert.Equal("Approved", (await Json(await payroll.GetAsync($"/api/v1/payroll/runs/{runId}"))).GetProperty("runStatus").GetString());

            var kinds = (await Json(await payroll.GetAsync($"/api/v1/payroll/runs/{runId}/returns"))).EnumerateArray().Select(r => r.GetProperty("kind").GetString()).ToArray();
            Assert.Equal(expected[country], kinds);
            foreach (var kind in kinds)
            {
                var file = await payroll.GetAsync($"/api/v1/payroll/runs/{runId}/returns/{kind}");
                Assert.True(file.IsSuccessStatusCode, $"{country} {kind}: {await file.Content.ReadAsStringAsync()}");
                var text = Encoding.UTF8.GetString(await file.Content.ReadAsByteArrayAsync());
                Assert.True(text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length >= 2 || kind is "esi" or "tds", $"{country} {kind} has no rows");
                if (kind == "epf-ecr") Assert.All(text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), l => Assert.Equal(11, l.Split("#~#").Length));
            }

            var bank = await payroll.GetAsync($"/api/v1/payroll/runs/{runId}/bank-file");
            Assert.True(bank.IsSuccessStatusCode, $"{country} bank file: {await bank.Content.ReadAsStringAsync()}");
            var content = Encoding.ASCII.GetString(await bank.Content.ReadAsByteArrayAsync());
            if (country == "US")
            {
                var lines = content.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                Assert.All(lines, l => Assert.Equal(94, l.Length));
                Assert.Equal(0, lines.Length % 10);
            }

            // Year-end: locked and published payroll feeds the country's annual statement.
            await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/lock", new { }));
            await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/publish", new { }));
            var leId = le.GetProperty("id").GetGuid();
            var yearEnd = await Json(await payroll.GetAsync($"/api/v1/payroll/year-end?legalEntityId={leId}&taxYear=2030"));
            Assert.Equal(expectedYearEnd[country], yearEnd.GetProperty("kind").GetString());
            var rows = yearEnd.GetProperty("rows");
            Assert.True(rows.GetArrayLength() > 0, $"{country} year-end has no rows");
            var employeeId = rows[0].GetProperty("employeeId").GetGuid();
            var pdf = await payroll.GetAsync($"/api/v1/payroll/year-end/{employeeId}/2030/pdf?legalEntityId={leId}");
            Assert.True(pdf.IsSuccessStatusCode, $"{country} year-end pdf: {await pdf.Content.ReadAsStringAsync()}");
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
            var summary = await payroll.GetAsync($"/api/v1/payroll/year-end/summary?legalEntityId={leId}&taxYear=2030");
            Assert.True(summary.IsSuccessStatusCode, $"{country} year-end summary: {await summary.Content.ReadAsStringAsync()}");
        }

        var employee = await factory.SignInAsync(Tenant, User("in.employee"));
        var mine = await Json(await employee.GetAsync("/api/v1/me/year-end"));
        Assert.Contains(mine.EnumerateArray(), y => y.GetProperty("taxYear").GetInt32() == 2030 && y.GetProperty("kind").GetString() == "form16");
        var own = await employee.GetAsync("/api/v1/me/year-end/2030/pdf");
        Assert.True(own.IsSuccessStatusCode, await own.Content.ReadAsStringAsync());
    }
}
