using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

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

        var effective = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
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
}
