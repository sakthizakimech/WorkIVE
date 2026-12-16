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
    public async Task Approved_payroll_produces_each_countrys_bank_file_and_returns()
    {
        var payroll = await factory.SignInAsync(Tenant, User("payroll"));
        var approvers = new List<HttpClient>();
        foreach (var login in new[] { "cfo", "payroll", "admin", "ceo", "chro" }) approvers.Add(await factory.SignInAsync(Tenant, User(login)));
        var entities = await Json(await payroll.GetAsync("/api/v1/organization/legal-entities"));
        var expected = new Dictionary<string, string[]>
        {
            ["AE"] = ["gpssa"], ["SA"] = ["gosi"], ["IN"] = ["epf-ecr", "esi", "pt", "tds"], ["GB"] = ["fps"], ["SG"] = ["cpf"], ["US"] = ["payroll-tax"]
        };

        Assert.Equal(expected.Count, entities.GetArrayLength());
        foreach (var le in entities.EnumerateArray())
        {
            var country = le.GetProperty("countryCode").GetString()!;
            var created = await payroll.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = le.GetProperty("id").GetGuid(), year = 2030, month = 7, runType = "Regular" });
            var runId = (await Json(created)).GetString();
            await Json(await payroll.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { employeeIds = (Guid[]?)null }));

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
        }
    }
}
