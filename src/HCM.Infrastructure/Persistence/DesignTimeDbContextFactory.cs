using HCM.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HCM.Infrastructure.Persistence;

/// <summary>Used by "dotnet ef" only. The connection string is read from HCM_MIGRATIONS_CONNECTION when commands need a database.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<HcmDbContext>
{
    public HcmDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("HCM_MIGRATIONS_CONNECTION")
            ?? "Server=localhost,1433;Database=WorkiveHcm;User Id=sa;Password=placeholder;TrustServerCertificate=True";
        var options = new DbContextOptionsBuilder<HcmDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsAssembly(typeof(HcmDbContext).Assembly.FullName))
            .Options;
        return new HcmDbContext(options, new TenantContext());
    }
}
