using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.MsSql;

namespace HCM.Integration.Tests;

/// <summary>
/// Hosts the real API against a throwaway SQL Server container. The database is migrated and the demo tenant seeded
/// on start-up exactly as in development; background job servers are switched off.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string DemoTenant = "demo";
    public const string DemoAdmin = "admin@demo-hcm.example";
    public const string DemoPassword = "Demo@Workive2026";
    public const string PlatformAdmin = "owner@platform.example";

    private readonly MsSqlContainer _sql = new MsSqlBuilder().WithImage("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private readonly string _files = Path.Combine(Path.GetTempPath(), "hcm-it-" + Guid.NewGuid().ToString("N"));

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        await _sql.StartAsync();
        // Building the client starts the host, which migrates and seeds before the first request.
        _ = CreateClient();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _sql.DisposeAsync();
        if (Directory.Exists(_files)) Directory.Delete(_files, recursive: true);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // UseSetting is visible to Program while services are registered (ConfigureAppConfiguration is applied too late for that).
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:Default"] = _sql.GetConnectionString().Replace("Database=master", "Database=WorkiveHcmTests"),
            ["Jobs:Storage"] = "InMemory",
            ["Jobs:RunServer"] = "false",
            ["Jobs:RegisterRecurring"] = "false",
            ["Redis:Configuration"] = "",
            ["Storage:Provider"] = "Local",
            ["Storage:LocalPath"] = _files,
            ["Seed:Demo"] = "true",
            ["Seed:DemoPassword"] = DemoPassword,
            ["Platform:AdminEmail"] = PlatformAdmin,
            ["Platform:AdminPassword"] = DemoPassword,
            ["RateLimits:SensitivePerMinute"] = "1000",
            ["RateLimits:BurstPerClient"] = "10000",
            ["RateLimits:PerSecondPerClient"] = "1000"
        };
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
    }

    /// <summary>A client signed in as the given user, sending the tenant header on every request (none for a platform admin).</summary>
    public async Task<HttpClient> SignInAsync(string? tenant = DemoTenant, string email = DemoAdmin, string password = DemoPassword)
    {
        var client = CreateClient();
        if (tenant is not null) client.DefaultRequestHeaders.Add("X-Tenant", tenant);
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { tenant, email, password });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        var token = body.GetProperty("tokens").GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
