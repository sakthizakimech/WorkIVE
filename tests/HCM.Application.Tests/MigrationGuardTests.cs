using System.Text.RegularExpressions;

namespace HCM.Application.Tests;

/// <summary>
/// Guards against migrations that would break existing rows: a column added with an empty-string default cannot be read back when the
/// property is an enum stored as text or a JSON list, and a migration present for one database but not the other leaves them out of step.
/// </summary>
public partial class MigrationGuardTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "HCM.Infrastructure"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static IEnumerable<string> Migrations(string relative) =>
        Directory.GetFiles(Path.Combine(Root(), relative), "2*.cs").Where(f => !f.EndsWith(".Designer.cs"));

    [Fact]
    public void No_migration_adds_a_column_with_an_empty_string_default()
    {
        var offenders = Migrations("src/HCM.Infrastructure/Persistence/Migrations").Concat(Migrations("src/HCM.Migrations.PostgreSql/Migrations"))
            .Where(f => File.ReadAllText(f).Contains("defaultValue: \"\"")).Select(Path.GetFileName).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Both_databases_have_the_same_migrations()
    {
        static HashSet<string> Names(IEnumerable<string> files) => files.Select(f => Stamp().Replace(Path.GetFileNameWithoutExtension(f), "")).ToHashSet();
        var sqlServer = Names(Migrations("src/HCM.Infrastructure/Persistence/Migrations"));
        var postgres = Names(Migrations("src/HCM.Migrations.PostgreSql/Migrations"));
        Assert.Empty(sqlServer.Except(postgres));
        Assert.Empty(postgres.Except(sqlServer));
    }

    [GeneratedRegex(@"^\d{14}_")]
    private static partial Regex Stamp();
}
