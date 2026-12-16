using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

[Collection(ApiCollection.Name)]
public class ApiTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    [Fact]
    public async Task Liveness_probe_is_anonymous()
    {
        var r = await factory.CreateClient().GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Public_plans_are_listed()
    {
        var plans = await Json(await factory.CreateClient().GetAsync("/api/v1/public/plans"));
        Assert.Contains(plans.EnumerateArray(), p => p.GetProperty("code").GetString() == "pro");
    }

    [Fact]
    public async Task Sign_in_page_gets_base_domains_and_tenant_branding()
    {
        var client = factory.CreateClient();
        var config = await client.GetAsync("/api/v1/public/app-config.js");
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        Assert.StartsWith("window.__HCM_CONFIG__={\"baseDomains\":[", await config.Content.ReadAsStringAsync());

        var demo = await Json(await client.GetAsync("/api/v1/public/tenants/demo"));
        Assert.True(demo.TryGetProperty("branding", out _));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/public/tenants/no-such-org")).StatusCode);
    }

    [Fact]
    public async Task Browser_errors_are_accepted_without_signing_in()
    {
        var client = factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/public/client-errors", new { message = "boom", stack = "at x", url = "/leave", source = "window", build = (string?)null });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
    }

    [Fact]
    public async Task Protected_endpoints_require_a_token()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Tenant", ApiFactory.DemoTenant);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/employees")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_rejected_with_a_generic_error()
    {
        var r = await factory.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new { tenant = ApiFactory.DemoTenant, email = ApiFactory.DemoAdmin, password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        var body = await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
        Assert.Equal("invalid_credentials", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Demo_tenant_has_employees_in_both_countries()
    {
        var client = await factory.SignInAsync();
        var page = await Json(await client.GetAsync("/api/v1/employees?pageSize=100"));
        Assert.True(page.GetProperty("total").GetInt32() >= 10);
        var entities = await Json(await client.GetAsync("/api/v1/organization/legal-entities"));
        var countries = entities.EnumerateArray().Select(e => e.GetProperty("countryCode").GetString()).ToHashSet();
        Assert.Contains("AE", countries);
        Assert.Contains("IN", countries);
    }

    [Fact]
    public async Task Me_returns_permissions_and_menu()
    {
        var client = await factory.SignInAsync();
        var me = await Json(await client.GetAsync("/api/v1/me"));
        Assert.True(me.GetProperty("isTenantAdmin").GetBoolean());
        Assert.NotEmpty(me.GetProperty("menu").EnumerateArray());
    }

    [Fact]
    public async Task Validation_errors_are_problem_details_with_field_errors()
    {
        var client = await factory.SignInAsync();
        var r = await client.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = Guid.NewGuid(), year = 2026, month = 13, runType = "Regular" });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var problem = await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("month", out _));
    }

    [Fact]
    public async Task Standard_reports_run()
    {
        var client = await factory.SignInAsync();
        var catalog = await Json(await client.GetAsync("/api/v1/reports"));
        Assert.True(catalog.GetArrayLength() >= 60, $"expected at least 60 standard reports, got {catalog.GetArrayLength()}");

        var failures = new List<string>();
        foreach (var report in catalog.EnumerateArray())
        {
            var response = await client.PostAsJsonAsync($"/api/v1/reports/{report.GetProperty("id").GetGuid()}/run", new { parameters = (object?)null, extraFilters = (object?)null, page = 1, pageSize = 50 });
            if (!response.IsSuccessStatusCode) failures.Add($"{report.GetProperty("code").GetString()}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Every_dataset_field_aggregate_and_filter_operator_runs()
    {
        var client = await factory.SignInAsync();
        var datasets = await Json(await client.GetAsync("/api/v1/reports/datasets"));
        var failures = new List<string>();

        async Task Preview(string dataset, string label, object spec)
        {
            var response = await client.PostAsJsonAsync("/api/v1/reports/preview", new { datasetCode = dataset, spec, parameters = (object?)null, pageSize = 20 });
            if (!response.IsSuccessStatusCode) failures.Add($"{dataset} / {label}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }

        foreach (var ds in datasets.EnumerateArray())
        {
            var code = ds.GetProperty("code").GetString()!;
            var fields = ds.GetProperty("fields").EnumerateArray()
                .Select(f => (Name: f.GetProperty("name").GetString()!, Type: f.GetProperty("type").GetString()!, Groupable: f.GetProperty("groupable").GetBoolean()))
                .ToList();

            // Every field expression, sorted by the first column.
            await Preview(code, "all fields", new { columns = fields.Select(f => new { field = f.Name }), sort = new[] { new { field = fields[0].Name, descending = true } } });

            // Grouping with every aggregate over a numeric field (or COUNT when there is none).
            var group = fields.FirstOrDefault(f => f.Groupable && f.Type == "String");
            var number = fields.FirstOrDefault(f => f.Type is "Number" or "Money");
            if (group.Name is not null)
            {
                var aggregates = number.Name is null ? new[] { "Count", "CountDistinct" } : new[] { "Sum", "Avg", "Count", "CountDistinct", "Min", "Max" };
                await Preview(code, "grouped", new
                {
                    columns = new object[] { new { field = group.Name } }.Concat(aggregates.Select(a => (object)new { field = number.Name ?? group.Name, aggregate = a })),
                    groupBy = new[] { group.Name },
                    sort = new[] { new { field = group.Name } }
                });
            }

            // Every filter operator on a field of the matching type.
            var text = fields.FirstOrDefault(f => f.Type == "String");
            var date = fields.FirstOrDefault(f => f.Type is "Date" or "DateTime");
            var filters = new List<(string Label, object Filter)>();
            if (text.Name is not null)
            {
                filters.Add(("contains", new { field = text.Name, op = "Contains", value = "A" }));
                filters.Add(("startsWith", new { field = text.Name, op = "StartsWith", value = "a" }));
                filters.Add(("eq", new { field = text.Name, op = "Eq", value = "x" }));
                filters.Add(("neq", new { field = text.Name, op = "Neq", value = "x" }));
                filters.Add(("in", new { field = text.Name, op = "In", value = new[] { "a", "b" } }));
                filters.Add(("notIn", new { field = text.Name, op = "NotIn", value = new[] { "a" } }));
                filters.Add(("isNull", new { field = text.Name, op = "IsNull" }));
                filters.Add(("notNull", new { field = text.Name, op = "NotNull" }));
            }
            if (date.Name is not null)
            {
                filters.Add(("inLastDays", new { field = date.Name, op = "InLastDays", value = 400 }));
                filters.Add(("inNextDays", new { field = date.Name, op = "InNextDays", value = 30 }));
                filters.Add(("thisMonth", new { field = date.Name, op = "ThisMonth" }));
                filters.Add(("thisYear", new { field = date.Name, op = "ThisYear" }));
                filters.Add(("between", new { field = date.Name, op = "Between", value = "2020-01-01", value2 = "2030-12-31" }));
                filters.Add(("gte", new { field = date.Name, op = "Gte", value = "2020-01-01" }));
            }
            if (number.Name is not null)
                filters.Add(("gt", new { field = number.Name, op = "Gt", value = 0 }));
            foreach (var (label, filter) in filters)
                await Preview(code, label, new { columns = new[] { new { field = fields[0].Name } }, filters = new[] { filter } });
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Employee_search_is_case_insensitive()
    {
        var client = await factory.SignInAsync();
        var upper = await Json(await client.GetAsync("/api/v1/employees?search=LAYLA"));
        var lower = await Json(await client.GetAsync("/api/v1/employees?search=layla"));
        Assert.True(upper.GetProperty("total").GetInt32() >= 1);
        Assert.Equal(upper.GetProperty("total").GetInt32(), lower.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Tenants_are_isolated_from_each_other()
    {
        var anonymous = factory.CreateClient();
        var subdomain = "it-" + Guid.NewGuid().ToString("N")[..10];
        var signup = await anonymous.PostAsJsonAsync("/api/v1/public/signup", new
        {
            companyName = "Isolation Test Co", subdomain, countryCode = "AE", baseCurrency = "AED", culture = "en", timeZone = "Asia/Dubai",
            adminName = "Isolation Admin", adminEmail = $"admin@{subdomain}.example", adminPassword = "Isolation2026A", adminPhone = (string?)null,
            planCode = "pro", estimatedEmployees = 10, acceptTerms = true
        });
        await Json(signup);

        var demo = await factory.SignInAsync();
        var demoEmployee = (await Json(await demo.GetAsync("/api/v1/employees?pageSize=1"))).GetProperty("items")[0].GetProperty("id").GetString();

        var other = await factory.SignInAsync(subdomain, $"admin@{subdomain}.example", "Isolation2026A");
        Assert.Equal(0, (await Json(await other.GetAsync("/api/v1/employees"))).GetProperty("total").GetInt32());
        // Another tenant's record answers exactly like an id that does not exist, so nothing leaks about it.
        var foreign = (await other.GetAsync($"/api/v1/employees/{demoEmployee}")).StatusCode;
        var missing = (await other.GetAsync($"/api/v1/employees/{Guid.NewGuid()}")).StatusCode;
        Assert.False(foreign is HttpStatusCode.OK);
        Assert.Equal(missing, foreign);

        // A token from one tenant cannot be replayed against another tenant's header.
        other.DefaultRequestHeaders.Remove("X-Tenant");
        other.DefaultRequestHeaders.Add("X-Tenant", ApiFactory.DemoTenant);
        Assert.False((await other.GetAsync("/api/v1/employees")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Payroll_run_calculates_for_the_uae_entity()
    {
        var client = await factory.SignInAsync();
        var entities = await Json(await client.GetAsync("/api/v1/organization/legal-entities"));
        var uae = entities.EnumerateArray().First(e => e.GetProperty("countryCode").GetString() == "AE").GetProperty("id").GetGuid();

        // A far-future month avoids clashing with the seeded runs.
        var created = await client.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = uae, year = 2030, month = 6, runType = "Regular", payDate = (string?)null, periodStart = (string?)null, periodEnd = (string?)null, notes = "integration" });
        var runId = (await Json(created)).GetString();

        var run = await Json(await client.PostAsJsonAsync($"/api/v1/payroll/runs/{runId}/calculate", new { employeeIds = (Guid[]?)null }));
        Assert.Equal("Calculated", run.GetProperty("runStatus").GetString());
        Assert.True(run.GetProperty("employeeCount").GetInt32() > 0);
        Assert.True(run.GetProperty("totalNet").GetDecimal() > 0);
        Assert.Equal(
            run.GetProperty("totalGross").GetDecimal() - run.GetProperty("totalDeductions").GetDecimal(),
            run.GetProperty("totalNet").GetDecimal());
    }

    [Fact]
    public async Task Platform_admin_signs_in_without_a_tenant_and_tenant_admins_cannot_reach_the_platform()
    {
        var platform = await factory.SignInAsync(tenant: null, email: ApiFactory.PlatformAdmin);
        var me = await Json(await platform.GetAsync("/api/v1/me"));
        Assert.True(me.GetProperty("isPlatformAdmin").GetBoolean());

        var metrics = await platform.GetAsync("/api/v1/platform/metrics");
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        var tenants = await Json(await platform.GetAsync("/api/v1/platform/tenants"));
        Assert.Contains(ApiFactory.DemoTenant, tenants.ToString());

        var tenantAdmin = await factory.SignInAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await tenantAdmin.GetAsync("/api/v1/platform/metrics")).StatusCode);
    }

    [Fact]
    public async Task First_legal_entity_in_a_new_country_brings_that_countrys_leave_types()
    {
        var anonymous = factory.CreateClient();
        var subdomain = "ct-" + Guid.NewGuid().ToString("N")[..10];
        await Json(await anonymous.PostAsJsonAsync("/api/v1/public/signup", new
        {
            companyName = "Country Test Co", subdomain, countryCode = "AE", baseCurrency = "AED", culture = "en", timeZone = "Asia/Dubai",
            adminName = "Country Admin", adminEmail = $"admin@{subdomain}.example", adminPassword = "Country2026A", adminPhone = (string?)null,
            planCode = "pro", estimatedEmployees = 10, acceptTerms = true
        }));
        var client = await factory.SignInAsync(subdomain, $"admin@{subdomain}.example", "Country2026A");
        static IEnumerable<string?> Countries(JsonElement types) => types.EnumerateArray().Select(t => t.GetProperty("countryCode").GetString());

        Assert.DoesNotContain("IN", Countries(await Json(await client.GetAsync("/api/v1/leave/types"))));

        await Json(await client.PostAsJsonAsync("/api/v1/organization/legal-entities", new
        {
            id = (Guid?)null, code = "IN01", name = "Country Test India Pvt Ltd", countryCode = "IN", baseCurrency = "INR", timeZone = "Asia/Kolkata",
            registrationNumber = (string?)null, taxNumber = (string?)null, address = (object?)null, employerBankId = (string?)null,
            payerBankRoutingCode = (string?)null, payerIban = (string?)null, isActive = true
        }));

        Assert.Contains("IN", Countries(await Json(await client.GetAsync("/api/v1/leave/types"))));
    }
}
