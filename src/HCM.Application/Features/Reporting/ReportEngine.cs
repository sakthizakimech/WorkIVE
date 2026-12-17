using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Reporting;

public enum Aggregate { None = 0, Sum = 1, Avg = 2, Count = 3, CountDistinct = 4, Min = 5, Max = 6 }
public enum FilterOp { Eq, Neq, Gt, Gte, Lt, Lte, In, NotIn, Contains, StartsWith, Between, IsNull, NotNull, InLastDays, InNextDays, ThisMonth, ThisYear }

public sealed record ReportColumn(string Field, string? Label = null, Aggregate Aggregate = Aggregate.None, string? Format = null);
public sealed record ReportFilter(string Field, FilterOp Op, JsonElement? Value = null, JsonElement? Value2 = null);
public sealed record ReportSort(string Field, bool Descending = false);
/// <summary>Calculated column evaluated per row with the rule engine (row fields are variables, e.g. "net / gross * 100").</summary>
public sealed record CalculatedField(string Name, string Label, string Expression, FieldType Type = FieldType.Number);
public sealed record PivotSpec(string RowField, string ColumnField, string ValueField, Aggregate Aggregate = Aggregate.Sum);
public sealed record ChartSpec(string Type, string? X, IReadOnlyList<string>? Y, string? Series);
public sealed record ReportParameter(string Name, string Label, FieldType Type, JsonElement? Default = null);

/// <summary>Report definition stored as JSON on <c>ReportDefinition.DefinitionJson</c>.</summary>
public sealed record ReportSpec(
    IReadOnlyList<ReportColumn> Columns,
    IReadOnlyList<ReportFilter>? Filters = null,
    IReadOnlyList<string>? GroupBy = null,
    IReadOnlyList<ReportSort>? Sort = null,
    IReadOnlyList<CalculatedField>? Calculated = null,
    PivotSpec? Pivot = null,
    ChartSpec? Chart = null,
    IReadOnlyList<ReportParameter>? Parameters = null,
    int? Limit = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    public static ReportSpec Parse(string json) => JsonSerializer.Deserialize<ReportSpec>(json, Json) ?? throw new DomainException("Report definition is empty.", "invalid_report");
    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

public sealed record ReportRunOptions(int Page = 1, int PageSize = 100, IReadOnlyList<ReportFilter>? ExtraFilters = null, IReadOnlyDictionary<string, JsonElement>? Parameters = null,
    bool AllRows = false);

public interface IReportEngine
{
    Task<ReportResult> RunAsync(string datasetCode, ReportSpec spec, ReportRunOptions options, CancellationToken ct);
}

/// <summary>
/// Compiles a <see cref="ReportSpec"/> into parameterised SQL against a whitelisted dataset, applies tenant and data-scope row security,
/// executes it with Dapper, then applies calculated fields, masking and pivoting in memory.
/// </summary>
public sealed class ReportEngine(IReportingConnection connection, ITenantContext tenant, IAccessService access, IExpressionEvaluator evaluator, IFeatureGate features)
    : IReportEngine
{
    public const int MaxRows = 50_000;

    public async Task<ReportResult> RunAsync(string datasetCode, ReportSpec spec, ReportRunOptions options, CancellationToken ct)
    {
        var ds = DatasetCatalog.Get(datasetCode);
        if (connection.Dialect == SqlDialect.PostgreSql) ds = PostgreSqlTranslator.ForPostgreSql(ds);
        await access.EnsurePermissionAsync(ds.Permission, ct);
        if (!await features.IsModuleEnabledAsync(ds.Module, ct)) throw new ForbiddenException($"Module '{ds.Module}' is not part of your plan.");
        if (spec.Columns.Count == 0) throw new DomainException("Select at least one column.", "no_columns");

        var p = new Dictionary<string, object?> { ["TenantId"] = tenant.RequireTenantId() };
        var sql = new StringBuilder();
        var grouped = spec.GroupBy is { Count: > 0 } || spec.Columns.Any(c => c.Aggregate != Aggregate.None);

        // Masking: drop sensitive fields the user may not see (aggregates over them are refused).
        var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in ds.Fields.Where(f => f.MaskCategory is not null))
            if (!await access.CanViewFieldAsync(f.MaskCategory!, null, ct)) hidden.Add(f.Name);

        // Grouped reports compute fields in an inner query and aggregate them outside it, because SQL Server
        // cannot aggregate expressions that contain subqueries (e.g. current salary).
        var inner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string Ref(DatasetField f)
        {
            if (!grouped) return f.Sql;
            if (!inner.TryGetValue(f.Name, out var a)) inner[f.Name] = a = $"g{inner.Count}";
            return $"q.[{a}]";
        }

        var selects = new List<string>();
        var meta = new List<ReportColumnMeta>();
        foreach (var col in spec.Columns)
        {
            var f = ds.Field(col.Field) ?? throw new DomainException($"Unknown field '{col.Field}' in dataset {ds.Code}.", "unknown_field");
            var alias = Alias(col);
            if (hidden.Contains(f.Name))
            {
                if (col.Aggregate != Aggregate.None) throw new ForbiddenException($"You are not allowed to aggregate '{f.Label}'.");
                selects.Add($"NULL AS [{alias}]");
                meta.Add(new ReportColumnMeta(alias, col.Label ?? f.Label, f.Type.ToString(), col.Format, true));
                continue;
            }
            // Flags (bit / boolean) cannot be summed or compared directly, so aggregate them as 0/1.
            var value = Ref(f);
            var numeric = f.Type == FieldType.Boolean ? $"CAST({value} AS int)" : value;
            var expr = col.Aggregate switch
            {
                Aggregate.Sum => $"SUM({numeric})",
                Aggregate.Avg => $"AVG(CAST({numeric} AS decimal(19,4)))",
                Aggregate.Count => $"COUNT({value})",
                Aggregate.CountDistinct => $"COUNT(DISTINCT {value})",
                Aggregate.Min => $"MIN({numeric})",
                Aggregate.Max => $"MAX({numeric})",
                _ => value
            };
            if (grouped && col.Aggregate == Aggregate.None && !(spec.GroupBy ?? []).Contains(col.Field, StringComparer.OrdinalIgnoreCase))
                throw new DomainException($"Column '{f.Label}' must be grouped or aggregated.", "invalid_grouping");
            selects.Add($"{expr} AS [{alias}]");
            var type = col.Aggregate is Aggregate.Count or Aggregate.CountDistinct ? FieldType.Number : f.Type;
            meta.Add(new ReportColumnMeta(alias, col.Label ?? (col.Aggregate == Aggregate.None ? f.Label : $"{col.Aggregate} of {f.Label}"), type.ToString(), col.Format, false));
        }

        var groupRefs = new List<string>();
        if (grouped && spec.GroupBy is { Count: > 0 })
            foreach (var g in spec.GroupBy)
            {
                var f = ds.Field(g) ?? throw new DomainException($"Unknown group field '{g}'.", "unknown_field");
                if (!f.Groupable) throw new DomainException($"'{f.Label}' cannot be grouped.", "not_groupable");
                groupRefs.Add(Ref(f));
            }

        if (grouped)
        {
            var innerSelects = inner.Select(kv => $"{ds.Field(kv.Key)!.Sql} AS [{kv.Value}]").ToList();
            if (innerSelects.Count == 0) innerSelects.Add("1 AS [g_]");
            sql.Append("SELECT ").Append(string.Join(", ", innerSelects)).Append(' ').Append(ds.FromSql);
        }
        else sql.Append("SELECT ").Append(string.Join(", ", selects)).Append(' ').Append(ds.FromSql);

        // Row-level security on employee scope.
        if (ds.EmployeeIdSql is not null && !await access.HasUnrestrictedScopeAsync(ds.Permission, ct))
        {
            var ids = await (await access.ScopedEmployeeIdsAsync(ds.Permission, ct)).ToListAsync(ct);
            p["ScopeIds"] = JsonSerializer.Serialize(ids);
            sql.Append(connection.Dialect == SqlDialect.PostgreSql
                ? $" AND {ds.EmployeeIdSql} IN (SELECT CAST(value AS uuid) FROM jsonb_array_elements_text(CAST(@ScopeIds AS jsonb)))"
                : $" AND {ds.EmployeeIdSql} IN (SELECT CAST([value] AS uniqueidentifier) FROM OPENJSON(@ScopeIds))");
        }

        var filters = (spec.Filters ?? []).Concat(options.ExtraFilters ?? []).ToList();
        var bag = new ParamBag(p);
        foreach (var filter in filters)
        {
            var f = ds.Field(filter.Field) ?? throw new DomainException($"Unknown filter field '{filter.Field}'.", "unknown_field");
            if (hidden.Contains(f.Name)) throw new ForbiddenException($"You are not allowed to filter on '{f.Label}'.");
            var v1 = Resolve(filter.Value, spec, options);
            var v2 = Resolve(filter.Value2, spec, options);
            sql.Append(" AND ").Append(BuildPredicate(f, filter.Op, v1, v2, bag));
        }

        if (grouped)
        {
            var body = sql.ToString();
            sql.Clear().Append("SELECT ").Append(string.Join(", ", selects)).Append(" FROM (").Append(body).Append(") q");
            if (groupRefs.Count > 0) sql.Append(" GROUP BY ").Append(string.Join(", ", groupRefs));
        }

        var orderParts = new List<string>();
        foreach (var s in spec.Sort ?? [])
        {
            var col = spec.Columns.FirstOrDefault(c => string.Equals(c.Field, s.Field, StringComparison.OrdinalIgnoreCase) || string.Equals(Alias(c), s.Field, StringComparison.OrdinalIgnoreCase));
            if (col is null) continue; // sorting only on selected columns keeps GROUP BY valid
            orderParts.Add($"[{Alias(col)}] {(s.Descending ? "DESC" : "ASC")}");
        }
        if (orderParts.Count == 0) orderParts.Add("1");
        sql.Append(" ORDER BY ").Append(string.Join(", ", orderParts));

        var limit = Math.Min(spec.Limit ?? MaxRows, MaxRows);
        int page = Math.Max(1, options.Page), size = options.AllRows ? limit : Math.Clamp(options.PageSize, 1, 1000);
        var offset = options.AllRows ? 0 : (page - 1) * size;
        if (offset >= limit) offset = Math.Max(0, limit - size);
        var take = Math.Min(size, limit - offset);
        p["Offset"] = offset;
        p["Take"] = take + 1; // one extra row tells us whether more exist
        sql.Append(" OFFSET @Offset ROWS FETCH NEXT @Take ROWS ONLY");

        var text = connection.Dialect == SqlDialect.PostgreSql ? PostgreSqlTranslator.Translate(sql.ToString()) : sql.ToString();
        var rows = (await connection.QueryAsync(text, p, ct)).ToList();
        var hasMore = rows.Count > take;
        if (hasMore) rows.RemoveAt(rows.Count - 1);

        // Calculated fields.
        foreach (var calc in spec.Calculated ?? [])
        {
            if (Common.Rules.ExpressionEvaluator.Validate(calc.Expression) is { } err) throw new DomainException($"Calculated field '{calc.Label}': {err}", "invalid_expression");
            meta.Add(new ReportColumnMeta(calc.Name, calc.Label, calc.Type.ToString(), null, false));
            foreach (var row in rows)
            {
                var vars = row.ToDictionary(k => k.Key, v => v.Value is DBNull ? null : v.Value, StringComparer.OrdinalIgnoreCase);
                try { row[calc.Name] = evaluator.Evaluate(calc.Expression, vars); }
                catch (DomainException) { row[calc.Name] = null; }
                catch (DivideByZeroException) { row[calc.Name] = null; }
            }
        }

        // Normalise DB types for JSON/export.
        var output = rows.Select(r => (IReadOnlyDictionary<string, object?>)r.ToDictionary(k => k.Key, v => Normalize(v.Value))).ToList();

        if (spec.Pivot is { } pivot) return Pivot(pivot, output, meta);
        return new ReportResult(meta, output, hasMore ? offset + output.Count + 1 : offset + output.Count, hasMore);
    }

    private static string Alias(ReportColumn c) => c.Aggregate == Aggregate.None ? c.Field : $"{c.Field}_{c.Aggregate.ToString().ToLowerInvariant()}";

    private static object? Normalize(object? v) => v switch
    {
        DBNull => null,
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DateTime.SpecifyKind(dt, DateTimeKind.Utc),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => v
    };

    private static JsonElement? Resolve(JsonElement? value, ReportSpec spec, ReportRunOptions options)
    {
        if (value is not { ValueKind: JsonValueKind.String } v) return value;
        var s = v.GetString();
        if (s is null || !s.StartsWith('@')) return value;
        var name = s[1..];
        if (options.Parameters is not null && options.Parameters.TryGetValue(name, out var supplied)) return supplied;
        return spec.Parameters?.FirstOrDefault(x => x.Name == name)?.Default;
    }

    private sealed class ParamBag(Dictionary<string, object?> values)
    {
        private int _next;
        public string Add(object? value)
        {
            var name = $"f{_next++}";
            values[name] = value;
            return "@" + name;
        }
    }

    private static string BuildPredicate(DatasetField f, FilterOp op, JsonElement? v1, JsonElement? v2, ParamBag bag)
    {
        string Param(JsonElement? v) => bag.Add(Convert(v, f.Type));
        return op switch
        {
            FilterOp.Eq => $"{f.Sql} = {Param(v1)}",
            FilterOp.Neq => $"({f.Sql} <> {Param(v1)} OR {f.Sql} IS NULL)",
            FilterOp.Gt => $"{f.Sql} > {Param(v1)}",
            FilterOp.Gte => $"{f.Sql} >= {Param(v1)}",
            FilterOp.Lt => $"{f.Sql} < {Param(v1)}",
            FilterOp.Lte => $"{f.Sql} <= {Param(v1)}",
            FilterOp.Between => $"{f.Sql} BETWEEN {Param(v1)} AND {Param(v2)}",
            FilterOp.Contains => $"{f.Sql} LIKE CONCAT('%', {Param(v1)}, '%')",
            FilterOp.StartsWith => $"{f.Sql} LIKE CONCAT({Param(v1)}, '%')",
            FilterOp.IsNull => $"{f.Sql} IS NULL",
            FilterOp.NotNull => $"{f.Sql} IS NOT NULL",
            FilterOp.In or FilterOp.NotIn => InList(f, op, v1, bag),
            FilterOp.InLastDays => $"{f.Sql} >= DATEADD(day, -{Param(v1)}, CAST(GETUTCDATE() AS date)) AND {f.Sql} <= GETUTCDATE()",
            FilterOp.InNextDays => $"{f.Sql} >= CAST(GETUTCDATE() AS date) AND {f.Sql} <= DATEADD(day, {Param(v1)}, CAST(GETUTCDATE() AS date))",
            FilterOp.ThisMonth => $"YEAR({f.Sql}) = YEAR(GETUTCDATE()) AND MONTH({f.Sql}) = MONTH(GETUTCDATE())",
            FilterOp.ThisYear => $"YEAR({f.Sql}) = YEAR(GETUTCDATE())",
            _ => throw new DomainException($"Unsupported operator {op}.", "invalid_operator")
        };
    }

    private static string InList(DatasetField f, FilterOp op, JsonElement? v, ParamBag bag)
    {
        if (v is not { ValueKind: JsonValueKind.Array } arr || arr.GetArrayLength() == 0) return op == FilterOp.In ? "1 = 0" : "1 = 1";
        var names = arr.EnumerateArray().Take(500).Select(item => bag.Add(Convert(item, f.Type))).ToList();
        return $"{f.Sql} {(op == FilterOp.In ? "IN" : "NOT IN")} ({string.Join(", ", names)})";
    }

    private static object? Convert(JsonElement? value, FieldType type)
    {
        if (value is not { } v || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        return type switch
        {
            FieldType.Number or FieldType.Money => v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : decimal.Parse(v.GetString()!, CultureInfo.InvariantCulture),
            FieldType.Boolean => v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : bool.Parse(v.GetString()!),
            FieldType.Date => v.ValueKind == JsonValueKind.Number ? v.GetInt32() : DateTime.Parse(v.GetString()!, CultureInfo.InvariantCulture).Date,
            FieldType.DateTime => v.ValueKind == JsonValueKind.Number ? v.GetInt32() : DateTime.Parse(v.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
            _ => v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : v.GetString()
        };
    }

    private static ReportResult Pivot(PivotSpec pivot, List<IReadOnlyDictionary<string, object?>> rows, List<ReportColumnMeta> meta)
    {
        string Key(object? o) => o switch { null => "(blank)", IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => o.ToString() ?? "" };
        var valueKey = meta.LastOrDefault(m => string.Equals(m.Key, pivot.ValueField, StringComparison.OrdinalIgnoreCase) || m.Key.StartsWith(pivot.ValueField + "_", StringComparison.OrdinalIgnoreCase))?.Key ?? pivot.ValueField;
        var columns = rows.Select(r => Key(r.GetValueOrDefault(pivot.ColumnField))).Distinct().OrderBy(x => x).ToList();
        var result = new List<IReadOnlyDictionary<string, object?>>();
        foreach (var g in rows.GroupBy(r => Key(r.GetValueOrDefault(pivot.RowField))))
        {
            var row = new Dictionary<string, object?> { [pivot.RowField] = g.Key };
            decimal total = 0;
            foreach (var c in columns)
            {
                var values = g.Where(r => Key(r.GetValueOrDefault(pivot.ColumnField)) == c).Select(r => r.GetValueOrDefault(valueKey)).Where(v => v is not null)
                    .Select(v => System.Convert.ToDecimal(v, CultureInfo.InvariantCulture)).ToList();
                var cell = pivot.Aggregate switch
                {
                    Aggregate.Count or Aggregate.CountDistinct => values.Count,
                    Aggregate.Avg => values.Count == 0 ? 0 : values.Average(),
                    Aggregate.Min => values.Count == 0 ? 0 : values.Min(),
                    Aggregate.Max => values.Count == 0 ? 0 : values.Max(),
                    _ => values.Sum()
                };
                row[c] = cell;
                total += cell;
            }
            row["__total"] = total;
            result.Add(row);
        }
        var rowMeta = meta.FirstOrDefault(m => m.Key == pivot.RowField) ?? new ReportColumnMeta(pivot.RowField, pivot.RowField, "String", null, false);
        var pivotMeta = new List<ReportColumnMeta> { rowMeta };
        pivotMeta.AddRange(columns.Select(c => new ReportColumnMeta(c, c, "Number", null, false)));
        pivotMeta.Add(new ReportColumnMeta("__total", "Total", "Number", null, false));
        return new ReportResult(pivotMeta, result, result.Count, false);
    }
}
