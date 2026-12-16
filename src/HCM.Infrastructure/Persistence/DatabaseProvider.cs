using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace HCM.Infrastructure.Persistence;

public enum DatabaseProvider { SqlServer = 0, PostgreSql = 1 }

/// <summary>The provider resolved at start-up, available from DI.</summary>
public sealed record DatabaseOptions(DatabaseProvider Provider);

/// <summary>
/// Chooses and configures the relational provider. <c>Database:Provider</c> selects it explicitly (SqlServer | PostgreSql);
/// otherwise a PostgreSQL connection string (a postgres:// URL or one with Host=) selects PostgreSQL, anything else SQL Server.
/// </summary>
public static class DatabaseProviders
{
    /// <summary>Assembly holding the PostgreSQL migrations (SQL Server migrations live in HCM.Infrastructure).</summary>
    public const string PostgreSqlMigrationsAssembly = "HCM.Migrations.PostgreSql";

    static DatabaseProviders()
    {
        // DateTime values are stored as "timestamp without time zone", matching SQL Server's datetime2 semantics (all values are UTC by convention).
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
    }

    public static DatabaseProvider Resolve(IConfiguration configuration) =>
        Resolve(configuration["Database:Provider"], configuration.GetConnectionString("Default"));

    public static DatabaseProvider Resolve(string? provider, string? connectionString)
    {
        if (!string.IsNullOrWhiteSpace(provider))
        {
            var p = provider.Replace("-", "").Replace("_", "").Trim().ToLowerInvariant();
            return p switch
            {
                "postgresql" or "postgres" or "npgsql" or "pg" => DatabaseProvider.PostgreSql,
                "sqlserver" or "mssql" => DatabaseProvider.SqlServer,
                _ => throw new InvalidOperationException($"Database:Provider '{provider}' is not supported. Use SqlServer or PostgreSql.")
            };
        }
        return LooksLikePostgreSql(connectionString) ? DatabaseProvider.PostgreSql : DatabaseProvider.SqlServer;
    }

    public static bool LooksLikePostgreSql(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return false;
        var cs = connectionString.TrimStart();
        return cs.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || cs.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            || cs.Contains("Host=", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Accepts the URL form that hosting platforms hand out (postgresql://user:pass@host:port/db?sslmode=require) as well as keyword form.</summary>
    public static string NormalizeConnectionString(string connectionString, DatabaseProvider provider)
    {
        if (provider != DatabaseProvider.PostgreSql) return connectionString;
        var cs = connectionString.Trim();
        if (!cs.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) && !cs.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)) return cs;

        var uri = new Uri(cs);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
        };
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var parts = uri.UserInfo.Split(':', 2);
            builder.Username = Uri.UnescapeDataString(parts[0]);
            if (parts.Length > 1) builder.Password = Uri.UnescapeDataString(parts[1]);
        }
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(kv[0]);
            var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
            if (key.Equals("sslmode", StringComparison.OrdinalIgnoreCase)) builder.SslMode = Enum.Parse<SslMode>(value.Replace("-", ""), ignoreCase: true);
            else builder[key] = value;
        }
        return builder.ConnectionString;
    }

    /// <summary>Applies the provider with the platform's defaults (migrations assembly, timeouts, single-query loading).</summary>
    public static DbContextOptionsBuilder Use(this DbContextOptionsBuilder options, DatabaseProvider provider, string connectionString)
    {
        var cs = NormalizeConnectionString(connectionString, provider);
        // No retrying execution strategy: the transaction pipeline behaviour uses explicit transactions.
        return provider switch
        {
            DatabaseProvider.PostgreSql => options.UseNpgsql(cs, npg =>
            {
                npg.MigrationsAssembly(PostgreSqlMigrationsAssembly);
                npg.CommandTimeout(60);
                npg.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery);
            }),
            _ => options.UseSqlServer(cs, sql =>
            {
                sql.MigrationsAssembly(typeof(HcmDbContext).Assembly.FullName);
                sql.CommandTimeout(60);
                sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery);
            })
        };
    }
}
