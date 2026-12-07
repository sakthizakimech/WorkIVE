namespace HCM.Domain.Common;

/// <summary>Evaluates rule / payroll formula expressions against named variables.</summary>
public interface IExpressionEvaluator
{
    decimal EvaluateDecimal(string expression, IReadOnlyDictionary<string, object?> variables);
    bool EvaluateBoolean(string expression, IReadOnlyDictionary<string, object?> variables);
    object? Evaluate(string expression, IReadOnlyDictionary<string, object?> variables);
}

public static class Modules
{
    public const string Core = "core";
    public const string Ess = "ess";
    public const string Employees = "employees";
    public const string Leave = "leave";
    public const string Attendance = "attendance";
    public const string Payroll = "payroll";
    public const string Assets = "assets";
    public const string Workflow = "workflow";
    public const string Reports = "reports";
    public const string Dashboards = "dashboards";
    public const string Api = "api";
    public const string Sso = "sso";

    public static readonly string[] All = [Core, Ess, Employees, Leave, Attendance, Payroll, Assets, Workflow, Reports, Dashboards, Api, Sso];
}
