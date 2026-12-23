using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using DotNet.Testcontainers.Containers;
using HCM.Application.Common.Abstractions;
using HCM.Infrastructure.Integrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Npgsql;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace HCM.Integration.Tests;

/// <summary>
/// Hosts the real API against a throwaway database. The database is migrated and the demo tenant seeded on start-up exactly as in
/// development; background job servers are switched off.
/// HCM_TEST_PROVIDER picks the provider (SqlServer by default, or PostgreSql). The database runs in a Testcontainers container unless
/// HCM_TEST_CONNECTION points at an existing server, in which case a fresh database with a unique name is created there.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string DemoTenant = "demo";
    public const string DemoAdmin = "admin@demo-hcm.example";
    public const string DemoPassword = "Demo@Workive2026";
    public const string PlatformAdmin = "owner@platform.example";

    public static bool PostgreSql { get; } =
        string.Equals(Environment.GetEnvironmentVariable("HCM_TEST_PROVIDER"), "PostgreSql", StringComparison.OrdinalIgnoreCase);

    private static readonly string? ExternalServer = Environment.GetEnvironmentVariable("HCM_TEST_CONNECTION");

    private readonly IDatabaseContainer? _container = ExternalServer is not null ? null
        : PostgreSql ? new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build()
        : new MsSqlBuilder().WithImage("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private string _connection = "";
    private readonly string _files = Path.Combine(Path.GetTempPath(), "hcm-it-" + Guid.NewGuid().ToString("N"));

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync()
    {
        if (_container is not null) await _container.StartAsync();
        var server = ExternalServer ?? _container!.GetConnectionString();
        var database = "workive_it_" + Guid.NewGuid().ToString("N")[..12];
        _connection = PostgreSql
            ? new NpgsqlConnectionStringBuilder(server) { Database = database }.ConnectionString
            : new SqlConnectionStringBuilder(server) { InitialCatalog = database, TrustServerCertificate = true }.ConnectionString;
        // Building the client starts the host, which migrates and seeds before the first request.
        _ = CreateClient();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        if (_container is not null) await _container.DisposeAsync();
        if (Directory.Exists(_files)) Directory.Delete(_files, recursive: true);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // UseSetting is visible to Program while services are registered (ConfigureAppConfiguration is applied too late for that).
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:Default"] = _connection,
            ["Database:Provider"] = PostgreSql ? "PostgreSql" : "SqlServer",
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
            ["Payments:Razorpay:KeyId"] = "rzp_test_integration",
            ["Payments:Razorpay:KeySecret"] = RazorpayStub.Secret,
            ["RateLimits:SensitivePerMinute"] = "1000",
            ["RateLimits:BurstPerClient"] = "10000",
            ["RateLimits:PerSecondPerClient"] = "1000"
        };
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        builder.ConfigureServices(s => s.AddHttpClient<IRazorpayCheckout, RazorpayCheckout>().ConfigurePrimaryHttpMessageHandler(() => new RazorpayStub()));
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
