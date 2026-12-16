using HCM.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HCM.Infrastructure.Persistence;

/// <summary>
/// Used by "dotnet ef" only. HCM_DB_PROVIDER picks the provider (SqlServer by default, or PostgreSql);
/// HCM_MIGRATIONS_CONNECTION supplies a connection string when a command needs a database.
/// SQL Server migrations live in this assembly, PostgreSQL migrations in HCM.Migrations.PostgreSql.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<HcmDbContext>
{
    public HcmDbContext CreateDbContext(string[] args)
    {
        var provider = DatabaseProviders.Resolve(Environment.GetEnvironmentVariable("HCM_DB_PROVIDER"), null);
        var connection = Environment.GetEnvironmentVariable("HCM_MIGRATIONS_CONNECTION") ?? (provider == DatabaseProvider.PostgreSql
            ? "Host=localhost;Database=workive_hcm;Username=postgres;Password=placeholder"
            : "Server=localhost,1433;Database=WorkiveHcm;User Id=sa;Password=placeholder;TrustServerCertificate=True");
        var options = new DbContextOptionsBuilder<HcmDbContext>();
        options.Use(provider, connection);
        return new HcmDbContext(options.Options, new TenantContext());
    }
}
