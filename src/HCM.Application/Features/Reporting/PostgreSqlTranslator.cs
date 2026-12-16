using System.Text;

namespace HCM.Application.Features.Reporting;

/// <summary>
/// Translates the T-SQL subset used by report datasets and the report engine into PostgreSQL. Report SQL is authored once, in T-SQL,
/// against whitelisted dataset definitions (users never supply SQL), so only the constructs those definitions use need handling:
/// <c>[identifier]</c>, GETUTCDATE, DATEDIFF, DATEADD, FORMAT, JSON_VALUE, YEAR/MONTH/DAY, DATENAME, ISNULL, LEN, LIKE (case-insensitive
/// on SQL Server, so ILIKE here), T-SQL type names, and bit comparisons on Is…/Has… columns. Identifiers stay unquoted: PostgreSQL folds them
/// to lower case, which is how the PostgreSQL model names every table and column.
/// </summary>
public static class PostgreSqlTranslator
{
    private const string UtcNow = "(now() at time zone 'utc')";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DatasetDefinition> Datasets = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The dataset as it must be written for PostgreSQL: Boolean fields written as <c>CASE … THEN 1 ELSE 0 END</c> (T-SQL has no boolean
    /// expressions) become real booleans so they compare with boolean filter values. Everything else is translated with the full statement.
    /// </summary>
    public static DatasetDefinition ForPostgreSql(DatasetDefinition ds) => Datasets.GetOrAdd(ds.Code, _ =>
        // A new instance (not "with"), so the field lookup is rebuilt from the rewritten fields.
        new DatasetDefinition(ds.Code, ds.Name, ds.Module, ds.Permission, ds.FromSql, ds.EmployeeIdSql,
            ds.Fields.Select(f => f.Type == FieldType.Boolean ? f with { Sql = BooleanCase(f.Sql) } : f).ToList(), ds.DefaultDateField));

    internal static string BooleanCase(string sql) => System.Text.RegularExpressions.Regex.Replace(sql,
        @"\bTHEN\s+([01])\s+ELSE\s+([01])\s+END\b",
        m => $"THEN {(m.Groups[1].Value == "1" ? "true" : "false")} ELSE {(m.Groups[2].Value == "1" ? "true" : "false")} END",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static string Translate(string tsql)
    {
        var sb = new StringBuilder(tsql.Length + 64);
        var i = 0;
        while (i < tsql.Length)
        {
            var c = tsql[i];
            if (c == '\'')
            {
                var end = SkipString(tsql, i);
                sb.Append(tsql, i, end - i);
                i = end;
                continue;
            }
            if (c == '[')
            {
                var close = tsql.IndexOf(']', i + 1);
                if (close < 0) throw new FormatException("Unterminated [identifier] in report SQL.");
                sb.Append('"').Append(tsql, i + 1, close - i - 1).Append('"');
                i = close + 1;
                continue;
            }
            if (IsIdentStart(c) && (i == 0 || !IsIdentChar(tsql[i - 1]) && tsql[i - 1] != '@'))
            {
                var start = i;
                while (i < tsql.Length && IsIdentChar(tsql[i])) i++;
                var word = tsql[start..i];
                var upper = word.ToUpperInvariant();

                var next = i;
                while (next < tsql.Length && char.IsWhiteSpace(tsql[next])) next++;
                if (next < tsql.Length && tsql[next] == '(' && IsTranslatedFunction(upper))
                {
                    var close = MatchParen(tsql, next);
                    var args = SplitArgs(tsql[(next + 1)..close]).Select(a => Translate(a.Trim())).ToList();
                    sb.Append(Function(upper, args));
                    i = close + 1;
                    continue;
                }
                if (IsBitColumn(word) && TryBitComparison(tsql, i, out var literal, out var consumed))
                {
                    sb.Append(word).Append(" = ").Append(literal);
                    i = consumed;
                    continue;
                }
                sb.Append(upper switch
                {
                    "LIKE" => "ILIKE",
                    "UNIQUEIDENTIFIER" => "uuid",
                    "BIT" => "boolean",
                    "DATETIME" or "DATETIME2" or "SMALLDATETIME" => "timestamp",
                    "NVARCHAR" => "varchar",
                    "NCHAR" => "char",
                    _ => word
                });
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static bool IsTranslatedFunction(string name) => name is "GETUTCDATE" or "GETDATE" or "SYSUTCDATETIME" or "DATEDIFF" or "DATEADD" or "FORMAT"
        or "JSON_VALUE" or "YEAR" or "MONTH" or "DAY" or "DATENAME" or "ISNULL" or "LEN";

    private static string Function(string name, IReadOnlyList<string> a) => name switch
    {
        "GETUTCDATE" or "GETDATE" or "SYSUTCDATETIME" => UtcNow,
        "DATEDIFF" => DateDiff(Unit(a, 3), a[1], a[2]),
        "DATEADD" => Unit(a, 3) is "quarter" or "qq" or "q"
            ? $"(({a[2]}) + ({a[1]}) * 3 * interval '1 month')"
            : $"(({a[2]}) + ({a[1]}) * interval '1 {IntervalUnit(Unit(a, 3))}')",
        "FORMAT" => $"to_char({Arg(a, 2, 0)}, {PgFormat(a[1])})",
        "JSON_VALUE" => $"(CAST({Arg(a, 2, 0)} AS jsonb) #>> {JsonPath(a[1])})",
        "YEAR" => $"CAST(date_part('year', {Arg(a, 1, 0)}) AS int)",
        "MONTH" => $"CAST(date_part('month', {Arg(a, 1, 0)}) AS int)",
        "DAY" => $"CAST(date_part('day', {Arg(a, 1, 0)}) AS int)",
        "DATENAME" => Unit(a, 2) switch
        {
            "weekday" or "dw" => $"trim(to_char({a[1]}, 'Day'))",
            "month" or "mm" or "m" => $"trim(to_char({a[1]}, 'Month'))",
            var u => $"CAST(date_part('{u}', {a[1]}) AS varchar)"
        },
        "ISNULL" => $"COALESCE({Arg(a, 2, 0)}, {a[1]})",
        "LEN" => $"length({Arg(a, 1, 0)})",
        _ => throw new InvalidOperationException(name)
    };

    private static string Arg(IReadOnlyList<string> a, int expected, int index) =>
        a.Count == expected ? a[index] : throw new FormatException($"Unexpected argument count in report SQL: expected {expected}, got {a.Count}.");

    private static string Unit(IReadOnlyList<string> a, int expected) => Arg(a, expected, 0).Trim().ToLowerInvariant();

    private static string DateDiff(string unit, string from, string to)
    {
        // T-SQL DATEDIFF counts boundaries crossed, not elapsed periods.
        string Part(string p, string x) => $"date_part('{p}', {x})";
        return unit switch
        {
            "year" or "yy" or "yyyy" => $"CAST(({Part("year", to)} - {Part("year", from)}) AS int)",
            "quarter" or "qq" or "q" => $"CAST((({Part("year", to)} - {Part("year", from)}) * 4 + {Part("quarter", to)} - {Part("quarter", from)}) AS int)",
            "month" or "mm" or "m" => $"CAST((({Part("year", to)} - {Part("year", from)}) * 12 + {Part("month", to)} - {Part("month", from)}) AS int)",
            "day" or "dd" or "d" => $"(CAST({to} AS date) - CAST({from} AS date))",
            "week" or "wk" or "ww" => $"CAST(floor((CAST({to} AS date) - CAST({from} AS date)) / 7.0) AS int)",
            "hour" or "hh" => $"CAST(floor(extract(epoch from (CAST({to} AS timestamp) - CAST({from} AS timestamp))) / 3600) AS int)",
            "minute" or "mi" or "n" => $"CAST(floor(extract(epoch from (CAST({to} AS timestamp) - CAST({from} AS timestamp))) / 60) AS int)",
            "second" or "ss" or "s" => $"CAST(extract(epoch from (CAST({to} AS timestamp) - CAST({from} AS timestamp))) AS bigint)",
            _ => throw new FormatException($"DATEDIFF unit '{unit}' is not supported on PostgreSQL.")
        };
    }

    private static string IntervalUnit(string unit) => unit switch
    {
        "year" or "yy" or "yyyy" => "year",
        "month" or "mm" or "m" => "month",
        "week" or "wk" or "ww" => "week",
        "day" or "dd" or "d" => "day",
        "hour" or "hh" => "hour",
        "minute" or "mi" or "n" => "minute",
        "second" or "ss" or "s" => "second",
        _ => throw new FormatException($"DATEADD unit '{unit}' is not supported on PostgreSQL.")
    };

    /// <summary>.NET format string (as T-SQL FORMAT takes) → to_char pattern.</summary>
    private static string PgFormat(string literal)
    {
        var f = Unquote(literal);
        var map = new (string From, string To)[]
        {
            ("yyyy", "YYYY"), ("yy", "YY"), ("MMMM", "FMMonth"), ("MMM", "Mon"), ("MM", "MM"), ("dddd", "FMDay"), ("ddd", "Dy"), ("dd", "DD"),
            ("HH", "HH24"), ("hh", "HH12"), ("mm", "MI"), ("ss", "SS"), ("tt", "AM"),
        };
        var sb = new StringBuilder();
        for (var i = 0; i < f.Length;)
        {
            var hit = map.FirstOrDefault(m => string.CompareOrdinal(f, i, m.From, 0, m.From.Length) == 0);
            if (hit.From is not null) { sb.Append(hit.To); i += hit.From.Length; }
            else { sb.Append(f[i]); i++; }
        }
        return "'" + sb.ToString().Replace("'", "''") + "'";
    }

    /// <summary>'$.a.b' → '{a,b}' for the #>> operator.</summary>
    private static string JsonPath(string literal)
    {
        var path = Unquote(literal).Trim();
        if (path.StartsWith("$")) path = path[1..];
        var parts = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return "'{" + string.Join(",", parts).Replace("'", "''") + "}'";
    }

    private static string Unquote(string literal)
    {
        var s = literal.Trim();
        if (s.StartsWith("N'", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        if (s.Length < 2 || s[0] != '\'' || s[^1] != '\'') throw new FormatException("Expected a string literal in report SQL.");
        return s[1..^1].Replace("''", "'");
    }

    private static bool IsBitColumn(string word) =>
        word.Length > 2 && (word.StartsWith("Is", StringComparison.Ordinal) && char.IsUpper(word[2])
            || word.Length > 3 && word.StartsWith("Has", StringComparison.Ordinal) && char.IsUpper(word[3]));

    /// <summary>Matches "= 0" / "= 1" after a bit column and returns the boolean literal and the position after it.</summary>
    private static bool TryBitComparison(string s, int i, out string literal, out int end)
    {
        literal = ""; end = i;
        var j = i;
        while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
        if (j >= s.Length || s[j] != '=') return false;
        j++;
        while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
        if (j >= s.Length || s[j] is not ('0' or '1') || j + 1 < s.Length && IsIdentChar(s[j + 1])) return false;
        literal = s[j] == '1' ? "true" : "false";
        end = j + 1;
        return true;
    }

    private static int SkipString(string s, int i)
    {
        i++;
        while (i < s.Length)
        {
            if (s[i] == '\'')
            {
                if (i + 1 < s.Length && s[i + 1] == '\'') { i += 2; continue; }
                return i + 1;
            }
            i++;
        }
        throw new FormatException("Unterminated string literal in report SQL.");
    }

    private static int MatchParen(string s, int open)
    {
        var depth = 0;
        for (var i = open; i < s.Length; i++)
        {
            if (s[i] == '\'') { i = SkipString(s, i) - 1; continue; }
            if (s[i] == '(') depth++;
            else if (s[i] == ')' && --depth == 0) return i;
        }
        throw new FormatException("Unbalanced parentheses in report SQL.");
    }

    private static List<string> SplitArgs(string s)
    {
        var args = new List<string>();
        if (string.IsNullOrWhiteSpace(s)) return args;
        int depth = 0, start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\'') { i = SkipString(s, i) - 1; continue; }
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth--;
            else if (s[i] == ',' && depth == 0) { args.Add(s[start..i]); start = i + 1; }
        }
        args.Add(s[start..]);
        return args;
    }

    private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';
    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
