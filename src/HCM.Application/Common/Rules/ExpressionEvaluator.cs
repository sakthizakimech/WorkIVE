using System.Collections.Concurrent;
using HCM.Domain.Common;
using NCalc;

namespace HCM.Application.Common.Rules;

/// <summary>
/// Rule/formula engine on NCalc. Supports arithmetic, comparisons, &&, ||, ternary (cond ? a : b), if(c,a,b),
/// Min/Max/Round/Floor/Ceiling/Abs and custom functions: Prorate(amount, paid, total), Between(x, lo, hi), Slab(x, 'limit:rate,...').
/// Variable names are case-insensitive.
/// </summary>
public sealed class ExpressionEvaluator : IExpressionEvaluator
{
    private static readonly ConcurrentDictionary<string, bool> ValidatedCache = new();

    public decimal EvaluateDecimal(string expression, IReadOnlyDictionary<string, object?> variables)
    {
        var result = EvaluateCore(expression, variables);
        return result switch
        {
            null => 0m,
            bool b => b ? 1m : 0m,
            IConvertible c => Convert.ToDecimal(c, System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new DomainException($"Expression '{expression}' did not produce a number.", "expression_type")
        };
    }

    public bool EvaluateBoolean(string expression, IReadOnlyDictionary<string, object?> variables)
    {
        var result = EvaluateCore(expression, variables);
        return result switch
        {
            bool b => b,
            null => false,
            IConvertible c => Convert.ToDecimal(c, System.Globalization.CultureInfo.InvariantCulture) != 0,
            _ => false
        };
    }

    /// <summary>Validates syntax and returns an error message or null.</summary>
    public static string? Validate(string expression)
    {
        if (ValidatedCache.TryGetValue(expression, out var ok) && ok) return null;
        var e = new Expression(Normalize(expression));
        if (e.HasErrors()) return e.Error?.Message ?? "Invalid expression.";
        ValidatedCache[expression] = true;
        return null;
    }

    public object? Evaluate(string expression, IReadOnlyDictionary<string, object?> variables) => EvaluateCore(expression, variables);

    private static object? EvaluateCore(string expression, IReadOnlyDictionary<string, object?> variables)
    {
        if (string.IsNullOrWhiteSpace(expression)) return null;
        var e = new Expression(Normalize(expression), ExpressionOptions.IgnoreCaseAtBuiltInFunctions | ExpressionOptions.DecimalAsDefault);
        var lookup = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in variables) lookup[k] = Coerce(v);
        e.EvaluateParameter += (name, args) =>
        {
            args.Result = lookup.TryGetValue(name, out var value) ? value : 0m;
        };
        e.EvaluateFunction += (name, args) =>
        {
            switch (name.ToLowerInvariant())
            {
                case "prorate":
                {
                    var amount = ToDec(args.Parameters.Evaluate(0));
                    var paid = ToDec(args.Parameters.Evaluate(1));
                    var total = ToDec(args.Parameters.Evaluate(2));
                    args.Result = total == 0 ? 0m : amount * paid / total;
                    break;
                }
                case "between":
                {
                    var x = ToDec(args.Parameters.Evaluate(0));
                    args.Result = x >= ToDec(args.Parameters.Evaluate(1)) && x <= ToDec(args.Parameters.Evaluate(2));
                    break;
                }
                case "slab":
                {
                    // Progressive slab: Slab(amount, '250000:0,500000:0.05,1000000:0.2,0:0.3') where 0 = no upper limit.
                    var x = ToDec(args.Parameters.Evaluate(0));
                    var spec = Convert.ToString(args.Parameters.Evaluate(1)) ?? "";
                    decimal tax = 0, lower = 0;
                    foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = part.Split(':');
                        var upper = decimal.Parse(kv[0], System.Globalization.CultureInfo.InvariantCulture);
                        var rate = decimal.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture);
                        if (upper == 0) upper = decimal.MaxValue;
                        if (x <= lower) break;
                        tax += (Math.Min(x, upper) - lower) * rate;
                        lower = upper;
                    }
                    args.Result = tax;
                    break;
                }
                case "floor": args.Result = Math.Floor(ToDec(args.Parameters.Evaluate(0))); break;
                case "ceiling": args.Result = Math.Ceiling(ToDec(args.Parameters.Evaluate(0))); break;
            }
        };
        try
        {
            return e.Evaluate();
        }
        catch (Exception ex) when (ex is not DomainException)
        {
            throw new DomainException($"Error evaluating expression '{expression}': {ex.Message}", "expression_error");
        }
    }

    /// <summary>Accepts C-style ternary "a ? b : c" by rewriting to if(a, b, c) for simple top-level cases.</summary>
    private static string Normalize(string expression)
    {
        var expr = expression.Trim();
        var q = TopLevelIndex(expr, '?');
        if (q < 0) return expr;
        var c = TopLevelIndex(expr[(q + 1)..], ':');
        if (c < 0) return expr;
        c += q + 1;
        return $"if({Normalize(expr[..q])}, {Normalize(expr[(q + 1)..c])}, {Normalize(expr[(c + 1)..])})";
    }

    private static int TopLevelIndex(string s, char ch)
    {
        var depth = 0;
        var inString = false;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\'') inString = !inString;
            if (inString) continue;
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth--;
            else if (s[i] == ch && depth == 0) return i;
        }
        return -1;
    }

    private static object? Coerce(object? v) => v switch
    {
        null => 0m,
        int i => (decimal)i,
        long l => (decimal)l,
        double d => (decimal)d,
        float f => (decimal)f,
        Guid g => g.ToString(),
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        Enum e => e.ToString(),
        _ => v
    };

    private static decimal ToDec(object? v) => v is null ? 0m : Convert.ToDecimal(v, System.Globalization.CultureInfo.InvariantCulture);
}
