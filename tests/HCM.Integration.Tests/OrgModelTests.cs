using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Features.Workflow;
using HCM.Domain.Tenancy;
using HCM.Domain.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HCM.Integration.Tests;

/// <summary>Regions, the legal-entity hierarchy and tenant-defined dimensions on the multinational demo tenant.</summary>
[Collection(ApiCollection.Name)]
public class OrgModelTests(ApiFactory factory)
{
    private const string Tenant = "mnc";
    private static string User(string login) => $"{login}@mnc-hcm.example";

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        return r.StatusCode == HttpStatusCode.NoContent ? default : await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage r)
    {
        Assert.False(r.IsSuccessStatusCode, $"expected a failure from {r.RequestMessage?.RequestUri}");
        var body = await r.Content.ReadFromJsonAsync<JsonElement>(ApiFactory.Json);
        return body.TryGetProperty("code", out var c) ? c.GetString() : body.ToString();
    }

    [Fact]
    public async Task Demo_tenant_has_regions_holding_structure_and_business_units()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var regions = await Json(await admin.GetAsync("/api/v1/organization/regions"));
        var gcc = regions.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "GCC");
        Assert.Equal(["AE", "SA"], gcc.GetProperty("countryCodes").EnumerateArray().Select(c => c.GetString()));

        var entities = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray().ToList();
        var holding = entities.Single(e => e.GetProperty("countryCode").GetString() == "AE");
        Assert.All(entities.Where(e => e.GetProperty("id").GetGuid() != holding.GetProperty("id").GetGuid()),
            e => Assert.Equal(holding.GetProperty("id").GetGuid(), e.GetProperty("parentId").GetGuid()));

        // Making the holding company a child of one of its subsidiaries would be a loop.
        var india = entities.Single(e => e.GetProperty("countryCode").GetString() == "IN");
        var loop = await admin.PostAsJsonAsync("/api/v1/organization/legal-entities", new
        {
            id = holding.GetProperty("id").GetGuid(), code = holding.GetProperty("code").GetString(), name = holding.GetProperty("name").GetString(),
            countryCode = "AE", baseCurrency = "AED", timeZone = holding.GetProperty("timeZone").GetString(), parentId = india.GetProperty("id").GetGuid()
        });
        Assert.Equal("hierarchy_cycle", await ErrorCode(loop));

        var dims = await Json(await admin.GetAsync("/api/v1/organization/dimensions"));
        var bu = dims.EnumerateArray().Single(d => d.GetProperty("code").GetString() == "BU");
        var values = bu.GetProperty("values").EnumerateArray().ToList();
        Assert.Equal(4, values.Count);
        Assert.True(values.Sum(v => v.GetProperty("employeeCount").GetInt32()) >= 150);
    }

    [Fact]
    public async Task Job_change_sets_dimensions_and_functional_manager_and_required_dimensions_are_enforced()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var dimension = (await Json(await admin.PostAsJsonAsync("/api/v1/organization/dimensions", new
        {
            code = "PROJ_T", name = new Dictionary<string, string> { ["en"] = "Project" }, isRequired = false, inJournal = true, order = 5
        }))).GetGuid();
        var alpha = (await Json(await admin.PostAsJsonAsync("/api/v1/organization/dimensions/values", new
        {
            dimensionId = dimension, code = "ALPHA", name = new Dictionary<string, string> { ["en"] = "Alpha" }
        }))).GetGuid();
        var alphaOne = (await Json(await admin.PostAsJsonAsync("/api/v1/organization/dimensions/values", new
        {
            dimensionId = dimension, code = "ALPHA1", name = new Dictionary<string, string> { ["en"] = "Alpha phase 1" }, parentId = alpha
        }))).GetGuid();
        // A value cannot sit below its own child.
        var cycle = await admin.PostAsJsonAsync("/api/v1/organization/dimensions/values", new
        {
            id = alpha, dimensionId = dimension, code = "ALPHA", name = new Dictionary<string, string> { ["en"] = "Alpha" }, parentId = alphaOne
        });
        Assert.Equal("hierarchy_cycle", await ErrorCode(cycle));

        // Two days on: tomorrow in UTC is already today in the tenant's time zone late in the evening.
        var effective = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        var list = (await Json(await admin.GetAsync("/api/v1/employees?pageSize=20"))).GetProperty("items").EnumerateArray().ToList();
        var detail = await Json(await admin.GetAsync($"/api/v1/employees/{list[^1].GetProperty("id").GetGuid()}"));
        var id = detail.GetProperty("id").GetGuid();
        var functional = list.First(e => e.GetProperty("id").GetGuid() != id);
        var buBefore = detail.GetProperty("dimensions").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());

        object Job(Dictionary<Guid, Guid>? dims) => new
        {
            employeeId = id, kind = "Transfer", effectiveFrom = effective.ToString("yyyy-MM-dd"),
            legalEntityId = detail.GetProperty("legalEntityId").GetGuid(), departmentId = detail.GetProperty("departmentId").GetGuid(),
            managerId = detail.GetProperty("managerId").ValueKind == JsonValueKind.Null ? (Guid?)null : detail.GetProperty("managerId").GetGuid(),
            functionalManagerId = functional.GetProperty("id").GetGuid(), jobTitle = detail.GetProperty("jobTitle").GetString(), dimensions = dims
        };

        // A value from another dimension is refused.
        var wrong = await admin.PostAsJsonAsync($"/api/v1/employees/{id}/job", Job(new() { [dimension] = Guid.Parse(buBefore.Values.FirstOrDefault() ?? Guid.Empty.ToString()) }));
        Assert.Equal("invalid_dimension_value", await ErrorCode(wrong));

        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{id}/job",
            Job(buBefore.ToDictionary(p => Guid.Parse(p.Key), p => Guid.Parse(p.Value!)).Append(new(dimension, alphaOne)).ToDictionary())));
        // Dated ahead, the change is only scheduled: the employee keeps today's set-up until it is due.
        var scheduled = await Json(await admin.GetAsync($"/api/v1/employees/{id}"));
        Assert.False(scheduled.GetProperty("dimensions").TryGetProperty(dimension.ToString(), out _));
        Assert.NotEqual(functional.GetProperty("id").GetString(), scheduled.GetProperty("functionalManagerId").ToString());
        await Json(await admin.PostAsJsonAsync("/api/v1/employees/scheduled-job-changes/apply", new { today = effective.ToString("yyyy-MM-dd") }));
        var after = await Json(await admin.GetAsync($"/api/v1/employees/{id}"));
        Assert.Equal(functional.GetProperty("id").GetGuid(), after.GetProperty("functionalManagerId").GetGuid());
        Assert.Equal(alphaOne, after.GetProperty("dimensions").GetProperty(dimension.ToString()).GetGuid());
        foreach (var (k, v) in buBefore) Assert.Equal(v, after.GetProperty("dimensions").GetProperty(k).GetString());

        // In use: the value cannot be deleted, the dimension can be made required.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"/api/v1/organization/dimension-items/Value/{alphaOne}")).StatusCode);
        await Json(await admin.PostAsJsonAsync("/api/v1/organization/dimensions", new
        {
            id = dimension, code = "PROJ_T", name = new Dictionary<string, string> { ["en"] = "Project" }, isRequired = true, inJournal = true, order = 5
        }));
        var missing = await admin.PostAsJsonAsync($"/api/v1/employees/{id}/job", Job(new()));
        Assert.Equal("dimension_required", await ErrorCode(missing));

        // Leave the tenant as other tests expect it.
        await Json(await admin.PostAsJsonAsync("/api/v1/organization/dimensions", new
        {
            id = dimension, code = "PROJ_T", name = new Dictionary<string, string> { ["en"] = "Project" }, isRequired = false, inJournal = true, order = 5, isActive = false
        }));
    }

    [Fact]
    public async Task Reports_roll_up_by_region_group_company_and_dimension()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var datasets = await Json(await admin.GetAsync("/api/v1/reports/datasets"));
        var employees = datasets.EnumerateArray().Single(d => d.GetProperty("code").GetString() == "employees");
        Assert.Contains(employees.GetProperty("fields").EnumerateArray(), f => f.GetProperty("name").GetString() == "dim_BU");

        var spec = new
        {
            columns = new object[] { new { field = "regionGroup" }, new { field = "region" }, new { field = "groupCompany" }, new { field = "dim_BU" }, new { field = "headcount", aggregate = "Sum" } },
            groupBy = new[] { "regionGroup", "region", "groupCompany", "dim_BU" }
        };
        var result = await Json(await admin.PostAsJsonAsync("/api/v1/reports/preview", new { datasetCode = "employees", spec, parameters = (object?)null, pageSize = 200 }));
        var rows = result.GetProperty("rows").EnumerateArray().ToList();
        string? Value(JsonElement row, string key) => row.EnumerateObject().First(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).Value.ToString();
        Assert.Contains(rows, r => Value(r, "region") == "Gulf (GCC)" && Value(r, "regionGroup") == "Europe, Middle East & Africa");
        Assert.Contains(rows, r => Value(r, "region") == "Asia Pacific" && Value(r, "regionGroup") == "Asia Pacific");
        Assert.Contains(rows, r => Value(r, "dim_BU") == "Technology");
        Assert.Single(rows.Select(r => Value(r, "groupCompany")).Distinct());

        var history = await admin.PostAsJsonAsync("/api/v1/reports/preview", new
        {
            datasetCode = "org_history",
            spec = new
            {
                columns = new object[] { new { field = "legalEntity" }, new { field = "headcount", aggregate = "Sum" } },
                filters = new object[] { new { field = "effectiveFrom", op = "Lte", value = "2025-01-01" }, new { field = "effectiveUntil", op = "Gte", value = "2025-01-01" } },
                groupBy = new[] { "legalEntity" }
            },
            parameters = (object?)null, pageSize = 50
        });
        Assert.NotEmpty((await Json(history)).GetProperty("rows").EnumerateArray());
    }

    [Fact]
    public async Task Position_headcount_is_enforced_vacancies_are_listed()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var list = (await Json(await admin.GetAsync("/api/v1/employees?pageSize=30"))).GetProperty("items").EnumerateArray().ToList();
        var first = await Json(await admin.GetAsync($"/api/v1/employees/{list[^3].GetProperty("id").GetGuid()}"));
        var second = await Json(await admin.GetAsync($"/api/v1/employees/{list[^4].GetProperty("id").GetGuid()}"));
        var department = first.GetProperty("departmentId").GetGuid();
        var lead = (await Json(await admin.PostAsJsonAsync("/api/v1/organization/positions", new
        {
            code = "T_LEAD", title = new Dictionary<string, string> { ["en"] = "Test lead" }, departmentId = department, headcount = 1
        }))).GetGuid();
        var vacancies = await Json(await admin.GetAsync("/api/v1/organization/positions?vacantOnly=true"));
        Assert.Contains(vacancies.EnumerateArray(), p => p.GetProperty("id").GetGuid() == lead && p.GetProperty("vacant").GetInt32() == 1);

        var setting = (await Json(await admin.PostAsJsonAsync("/api/v1/config/settings", new
        {
            key = "employees.general", scope = "Tenant", valueJson = "{\"enforcePositionHeadcount\":true}",
            effectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1).ToString("yyyy-MM-dd")
        }))).GetGuid();
        try
        {
            object Move(JsonElement e, int days) => new
            {
                employeeId = e.GetProperty("id").GetGuid(), kind = "Promotion", effectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days).ToString("yyyy-MM-dd"),
                legalEntityId = e.GetProperty("legalEntityId").GetGuid(), departmentId = e.GetProperty("departmentId").GetGuid(), positionId = lead,
                managerId = e.GetProperty("managerId").ValueKind == JsonValueKind.Null ? (Guid?)null : e.GetProperty("managerId").GetGuid(), jobTitle = "Test lead"
            };
            await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{first.GetProperty("id").GetGuid()}/job", Move(first, 1)));
            await Json(await admin.PostAsJsonAsync("/api/v1/employees/scheduled-job-changes/apply",
                new { today = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd") }));
            var full = await admin.PostAsJsonAsync($"/api/v1/employees/{second.GetProperty("id").GetGuid()}/job", Move(second, 1));
            Assert.Equal("position_full", await ErrorCode(full));
            vacancies = await Json(await admin.GetAsync("/api/v1/organization/positions?vacantOnly=true"));
            Assert.DoesNotContain(vacancies.EnumerateArray(), p => p.GetProperty("id").GetGuid() == lead);
        }
        finally
        {
            await admin.DeleteAsync($"/api/v1/config/settings/values/{setting}");
        }
    }

    [Fact]
    public async Task Position_manager_approver_is_the_holder_of_the_position_above_skipping_vacancies()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var me = await Json(await (await factory.SignInAsync(Tenant, User("sg.head"))).GetAsync("/api/v1/me"));
        var head = await Json(await admin.GetAsync($"/api/v1/employees/{me.GetProperty("employeeId").GetGuid()}"));
        var list = (await Json(await admin.GetAsync("/api/v1/employees?pageSize=40"))).GetProperty("items").EnumerateArray().ToList();
        var member = await Json(await admin.GetAsync($"/api/v1/employees/{list[^6].GetProperty("id").GetGuid()}"));

        async Task<Guid> Position(string code, Guid department, Guid? reportsTo) => (await Json(await admin.PostAsJsonAsync("/api/v1/organization/positions", new
        {
            code, title = new Dictionary<string, string> { ["en"] = code }, departmentId = department, reportsToPositionId = reportsTo, headcount = 1
        }))).GetGuid();
        var top = await Position("T_TOP", head.GetProperty("departmentId").GetGuid(), null);
        var middle = await Position("T_MIDDLE", member.GetProperty("departmentId").GetGuid(), top); // left vacant
        var seat = await Position("T_SEAT", member.GetProperty("departmentId").GetGuid(), middle);

        var effective = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2).ToString("yyyy-MM-dd");
        foreach (var (e, position) in new[] { (head, top), (member, seat) })
            await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{e.GetProperty("id").GetGuid()}/job", new
            {
                employeeId = e.GetProperty("id").GetGuid(), kind = "Promotion", effectiveFrom = effective, legalEntityId = e.GetProperty("legalEntityId").GetGuid(),
                departmentId = e.GetProperty("departmentId").GetGuid(), positionId = position, jobTitle = e.GetProperty("jobTitle").GetString(),
                managerId = e.GetProperty("managerId").ValueKind == JsonValueKind.Null ? (Guid?)null : e.GetProperty("managerId").GetGuid()
            }));
        await Json(await admin.PostAsJsonAsync("/api/v1/employees/scheduled-job-changes/apply", new { today = effective }));

        await using var scope = factory.Services.CreateAsyncScope();
        var tenantId = await scope.ServiceProvider.GetRequiredService<IReadStore>().Query<HCM.Domain.Tenancy.Tenant>().Where(t => t.Subdomain == Tenant).Select(t => t.Id).SingleAsync();
        using var _ = scope.ServiceProvider.GetRequiredService<ITenantContext>().BeginScope(tenantId);
        var approvers = await scope.ServiceProvider.GetRequiredService<IApproverResolver>()
            .ResolveAsync(ApproverType.PositionManager, null, member.GetProperty("id").GetGuid(), Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(me.GetProperty("userId").GetGuid(), Assert.Single(approvers).UserId);
    }

    [Fact]
    public async Task Employees_filter_by_region_tree_and_dimension_and_sort_by_name()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var regions = (await Json(await admin.GetAsync("/api/v1/organization/regions"))).EnumerateArray().ToList();
        Guid Region(string code) => regions.Single(r => r.GetProperty("code").GetString() == code).GetProperty("id").GetGuid();
        async Task<List<JsonElement>> Employees(string query) =>
            (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=200&{query}"))).GetProperty("items").EnumerateArray().ToList();

        var gcc = await Employees($"regionId={Region("GCC")}");
        Assert.NotEmpty(gcc);
        Assert.All(gcc, e => Assert.Contains(e.GetProperty("countryCode").GetString(), new[] { "AE", "SA" }));
        // EMEA has no countries of its own: it reaches GCC and Europe through its sub-regions.
        var emea = await Employees($"regionId={Region("EMEA")}");
        Assert.Contains(emea, e => e.GetProperty("countryCode").GetString() == "GB");
        Assert.True(emea.Count > gcc.Count);

        var bu = (await Json(await admin.GetAsync("/api/v1/organization/dimensions"))).EnumerateArray().Single(d => d.GetProperty("code").GetString() == "BU");
        var tech = bu.GetProperty("values").EnumerateArray().Single(v => v.GetProperty("code").GetString() == "TECH");
        var techPeople = await Employees($"dimensionValueId={tech.GetProperty("id").GetGuid()}");
        Assert.Equal(tech.GetProperty("employeeCount").GetInt32(), techPeople.Count);

        var desc = (await Employees("sort=-name")).Select(e => e.GetProperty("displayName").GetString()).ToList();
        Assert.Equal(desc.OrderByDescending(n => n, StringComparer.Ordinal).ToList(), desc, StringComparer.Ordinal);

        // A wrong value is corrected without a new job record.
        var id = techPeople[0].GetProperty("id").GetGuid();
        var before = await Json(await admin.GetAsync($"/api/v1/employees/{id}"));
        var ops = bu.GetProperty("values").EnumerateArray().Single(v => v.GetProperty("code").GetString() == "OPS").GetProperty("id").GetGuid();
        var body = new { employeeId = id, dimensions = new Dictionary<Guid, Guid> { [bu.GetProperty("id").GetGuid()] = ops } };
        var put = await admin.PutAsJsonAsync($"/api/v1/employees/{id}/dimensions", body);
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        var after = await Json(await admin.GetAsync($"/api/v1/employees/{id}"));
        Assert.Equal(ops, after.GetProperty("dimensions").GetProperty(bu.GetProperty("id").GetString()!).GetGuid());
        Assert.Equal(before.GetProperty("jobHistory").GetArrayLength(), after.GetProperty("jobHistory").GetArrayLength());
    }

    [Fact]
    public async Task Dimensions_values_and_custom_fields_apply_only_where_configured()
    {
        var admin = await factory.SignInAsync(Tenant, User("admin"));
        var entities = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray().ToList();
        Guid Company(string country) => entities.Single(e => e.GetProperty("countryCode").GetString() == country).GetProperty("id").GetGuid();
        async Task<List<JsonElement>> Dimensions(Guid le) => (await Json(await admin.GetAsync($"/api/v1/organization/dimensions?legalEntityId={le}"))).EnumerateArray().ToList();

        // The demo Project dimension applies to Asia Pacific only.
        var sgDims = await Dimensions(Company("SG"));
        var project = sgDims.Single(d => d.GetProperty("code").GetString() == "PROJECT");
        Assert.DoesNotContain(await Dimensions(Company("AE")), d => d.GetProperty("code").GetString() == "PROJECT");
        var projectId = project.GetProperty("id").GetGuid();
        var alpha = project.GetProperty("values").EnumerateArray().Single(v => v.GetProperty("code").GetString() == "ALPHA").GetProperty("id").GetGuid();
        var indiaOnly = (await Json(await admin.PostAsJsonAsync("/api/v1/organization/dimensions/values", new
        {
            dimensionId = projectId, code = "GAMMA_IN", name = new Dictionary<string, string> { ["en"] = "Gamma (India)" }, countryCodes = new[] { "IN" }
        }))).GetGuid();
        Assert.DoesNotContain((await Dimensions(Company("SG"))).Single(d => d.GetProperty("id").GetGuid() == projectId).GetProperty("values").EnumerateArray(),
            v => v.GetProperty("id").GetGuid() == indiaOnly);

        var people = (await Json(await admin.GetAsync("/api/v1/employees?pageSize=200"))).GetProperty("items").EnumerateArray().ToList();
        Guid Person(string country) => people.First(e => e.GetProperty("countryCode").GetString() == country && e.GetProperty("status").GetString() == "Active").GetProperty("id").GetGuid();
        Task<HttpResponseMessage> Correct(Guid id, Guid value) =>
            admin.PutAsJsonAsync($"/api/v1/employees/{id}/dimensions", new { employeeId = id, dimensions = new Dictionary<Guid, Guid> { [projectId] = value } });

        var sg = Person("SG");
        Assert.Equal("invalid_dimension_value", await ErrorCode(await Correct(sg, indiaOnly)));
        await Json(await Correct(sg, alpha));
        Assert.Equal(alpha, (await Json(await admin.GetAsync($"/api/v1/employees/{sg}"))).GetProperty("dimensions").GetProperty(projectId.ToString()).GetGuid());

        // A UAE employee is outside Asia Pacific: the Project value is not kept.
        var ae = Person("AE");
        await Json(await Correct(ae, alpha));
        Assert.False((await Json(await admin.GetAsync($"/api/v1/employees/{ae}"))).GetProperty("dimensions").TryGetProperty(projectId.ToString(), out _));

        // A custom field limited to the Singapore company is listed for it only.
        await Json(await admin.PostAsJsonAsync("/api/v1/organization/custom-fields", new
        {
            entityType = "Employee", key = "sg_pass_type", label = new Dictionary<string, string> { ["en"] = "Pass type" }, fieldType = "Text", isRequired = false,
            isSensitive = false, order = 1, legalEntityIds = new[] { Company("SG") }
        }));
        async Task<bool> Listed(string country) => (await Json(await admin.GetAsync($"/api/v1/organization/custom-fields/Employee?legalEntityId={Company(country)}")))
            .EnumerateArray().Any(f => f.GetProperty("key").GetString() == "sg_pass_type");
        Assert.True(await Listed("SG"));
        Assert.False(await Listed("AE"));
    }
}
