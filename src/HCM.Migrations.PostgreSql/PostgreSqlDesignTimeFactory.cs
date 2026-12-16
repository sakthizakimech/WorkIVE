using HCM.Infrastructure.Identity;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HCM.Migrations.PostgreSql;

/// <summary>
/// Used by "dotnet ef" for the PostgreSQL migrations:
/// <c>dotnet ef migrations add &lt;Name&gt; -p src/HCM.Migrations.PostgreSql -s src/HCM.Migrations.PostgreSql -o Migrations</c>.
/// HCM_MIGRATIONS_CONNECTION supplies a connection string when a command needs a database.
/// </summary>
public sealed class PostgreSqlDesignTimeFactory : IDesignTimeDbContextFactory<HcmDbContext>
{
    public HcmDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("HCM_MIGRATIONS_CONNECTION") ?? "Host=localhost;Database=workive_hcm;Username=postgres;Password=placeholder";
        var options = new DbContextOptionsBuilder<HcmDbContext>();
        options.Use(DatabaseProvider.PostgreSql, connection);
        return new HcmDbContext(options.Options, new TenantContext());
    }
}
