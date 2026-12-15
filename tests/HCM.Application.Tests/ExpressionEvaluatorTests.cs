using HCM.Application.Common.Rules;
using HCM.Domain.Common;

namespace HCM.Application.Tests;

public class ExpressionEvaluatorTests
{
    private readonly ExpressionEvaluator _eval = new();
    private static Dictionary<string, object?> Vars(params (string Key, object? Value)[] pairs) => pairs.ToDictionary(p => p.Key, p => p.Value);

    [Theory]
    [InlineData("BASIC * 0.25", 2500)]
    [InlineData("basic + HOUSING", 14000)]
    [InlineData("Round(BASIC / 3, 2)", 3333.33)]
    [InlineData("Max(BASIC, HOUSING)", 10000)]
    [InlineData("UNKNOWN + 1", 1)]
    public void Evaluates_arithmetic_with_case_insensitive_variables(string formula, double expected) =>
        Assert.Equal((decimal)expected, _eval.EvaluateDecimal(formula, Vars(("BASIC", 10000m), ("HOUSING", 4000m))));

    [Fact]
    public void Supports_c_style_ternary() =>
        Assert.Equal(500m, _eval.EvaluateDecimal("DAYS > 5 ? 500 : 0", Vars(("DAYS", 6))));

    [Fact]
    public void Supports_nested_ternary() =>
        Assert.Equal(2m, _eval.EvaluateDecimal("X > 10 ? 3 : X > 5 ? 2 : 1", Vars(("X", 7))));

    [Fact]
    public void Prorate_divides_by_total_days() =>
        Assert.Equal(5000m, _eval.EvaluateDecimal("Prorate(BASIC, PAID_DAYS, WORKING_DAYS)", Vars(("BASIC", 10000m), ("PAID_DAYS", 15), ("WORKING_DAYS", 30))));

    [Fact]
    public void Prorate_with_zero_total_is_zero() =>
        Assert.Equal(0m, _eval.EvaluateDecimal("Prorate(1000, 10, 0)", Vars()));

    [Fact]
    public void Slab_computes_progressive_amounts()
    {
        // 0–250k at 0, 250k–500k at 5% (12,500), 500k–600k at 20% (20,000).
        Assert.Equal(32500m, _eval.EvaluateDecimal("Slab(INCOME, '250000:0,500000:0.05,1000000:0.2,0:0.3')", Vars(("INCOME", 600000m))));
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(11, false)]
    public void Between_is_inclusive(int x, bool expected) =>
        Assert.Equal(expected, _eval.EvaluateBoolean("Between(X, 3, 10)", Vars(("X", x))));

    [Fact]
    public void Boolean_rules_combine_conditions()
    {
        var vars = Vars(("serviceYears", 2.5m), ("countryCode", "AE"));
        Assert.True(_eval.EvaluateBoolean("serviceYears >= 1 && countryCode == 'AE'", vars));
        Assert.False(_eval.EvaluateBoolean("serviceYears >= 3 || countryCode == 'IN'", vars));
    }

    [Fact]
    public void Floor_and_ceiling_work_on_decimals()
    {
        Assert.Equal(2m, _eval.EvaluateDecimal("Floor(2.7)", Vars()));
        Assert.Equal(3m, _eval.EvaluateDecimal("Ceiling(2.1)", Vars()));
    }

    [Fact]
    public void Empty_expression_is_zero() => Assert.Equal(0m, _eval.EvaluateDecimal("  ", Vars()));

    [Fact]
    public void Syntax_errors_are_reported_by_validate()
    {
        Assert.Null(ExpressionEvaluator.Validate("BASIC * 2"));
        Assert.NotNull(ExpressionEvaluator.Validate("BASIC * (2"));
    }

    [Fact]
    public void Runtime_errors_surface_as_domain_errors() =>
        Assert.ThrowsAny<DomainException>(() => _eval.EvaluateDecimal("BASIC * (2", Vars(("BASIC", 1m))));
}
