using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HCM.Infrastructure.Persistence;

/// <summary>
/// PostgreSQL-specific mapping applied after every entity configuration:
/// <list type="bullet">
/// <item>Table and column names are lower-cased. PostgreSQL folds unquoted identifiers to lower case, so hand-written SQL
/// (report datasets, row locks) works unchanged on both providers.</item>
/// <item>Filtered-index predicates written in T-SQL ("[IsDeleted] = 0") are rewritten for PostgreSQL.</item>
/// <item>Text columns use the case-insensitive <c>citext</c> type, matching SQL Server's default case-insensitive collation
/// for equality, uniqueness, sorting and searches.</item>
/// </list>
/// </summary>
internal static partial class PostgreSqlModel
{
    public static void Apply(ModelBuilder b)
    {
        b.HasPostgresExtension("citext");
        foreach (var et in b.Model.GetEntityTypes())
        {
            if (et.GetTableName() is { } table) et.SetTableName(table.ToLowerInvariant());
            foreach (var p in et.GetProperties())
            {
                p.SetColumnName(p.GetColumnName().ToLowerInvariant());
                if (p.ClrType == typeof(string) && p.GetColumnType() is null && p.GetValueConverter() is null) p.SetColumnType("citext");
            }
            foreach (var ix in et.GetIndexes())
                if (ix.GetFilter() is { } filter) ix.SetFilter(TranslateFilter(filter));
        }
    }

    internal static string TranslateFilter(string tsql)
    {
        var sql = BracketIdentifier().Replace(tsql, m => m.Groups[1].Value.ToLowerInvariant());
        return BooleanComparison().Replace(sql, m => $"{m.Groups[1].Value} = {(m.Groups[2].Value == "1" ? "true" : "false")}");
    }

    [GeneratedRegex(@"\[(\w+)\]")]
    private static partial Regex BracketIdentifier();

    [GeneratedRegex(@"\b((?:is|has)\w*)\s*=\s*([01])\b", RegexOptions.IgnoreCase)]
    private static partial Regex BooleanComparison();
}
