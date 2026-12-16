using HCM.Domain.Common;

namespace HCM.Domain.Payroll;

/// <summary>Context passed to a country rule for one employee and period.</summary>
public sealed record PayrollCalculationContext(
    Guid EmployeeId,
    string CountryCode,
    string? Nationality,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    int PeriodMonthIndex,
    DateOnly HireDate,
    int? Age,
    decimal YearsOfService,
    IReadOnlyDictionary<string, decimal> ComponentAmounts,
    IReadOnlyCollection<PayComponent> Components,
    decimal TaxableEarnings,
    decimal YearToDateTaxableEarnings,
    decimal YearToDateTaxPaid,
    string StatutoryJson,
    string? StateCode,
    EmployeeTaxData? Tax = null)
{
    public EmployeeTaxData TaxData => Tax ?? EmployeeTaxData.Default;
}

public sealed record StatutoryLine(string Code, string Name, PayComponentType Type, decimal Amount, string? Note = null);

public sealed record EndOfServiceContext(
    string CountryCode,
    DateOnly HireDate,
    DateOnly LastWorkingDate,
    decimal LastBasicMonthly,
    decimal LastGrossMonthly,
    Employees.TerminationType TerminationType,
    Employees.ContractType ContractType,
    decimal UnpaidLeaveDays,
    string StatutoryJson,
    int? Age = null);

public sealed record EndOfServiceResult(decimal Amount, decimal ServiceYears, string Breakdown);

/// <summary>Strategy for country-specific statutory payroll: tax, social security, end-of-service/gratuity.</summary>
public interface IPayrollCountryRule
{
    string CountryCode { get; }

    /// <summary>First month of the statutory tax year (India and the UK: April). Null uses the payroll setting.</summary>
    int? TaxYearStartMonth => null;

    /// <summary>Codes of the income-tax lines this rule produces, used to total tax already withheld in the tax year.</summary>
    IReadOnlyCollection<string> IncomeTaxCodes => [];

    IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext context);
    EndOfServiceResult CalculateEndOfService(EndOfServiceContext context);
}

public interface IPayrollCountryRuleRegistry
{
    IPayrollCountryRule? Resolve(string countryCode);
    IReadOnlyCollection<string> SupportedCountries { get; }
}

public sealed class PayrollCountryRuleRegistry(IEnumerable<IPayrollCountryRule> rules) : IPayrollCountryRuleRegistry
{
    private readonly Dictionary<string, IPayrollCountryRule> _rules = rules.ToDictionary(r => r.CountryCode, StringComparer.OrdinalIgnoreCase);
    public IPayrollCountryRule? Resolve(string countryCode) => _rules.GetValueOrDefault(countryCode);
    public IReadOnlyCollection<string> SupportedCountries => _rules.Keys;
}

/// <summary>Fallback rule for countries with no statutory implementation: no statutory deductions, no EOS.</summary>
public sealed class NoStatutoryRule(string countryCode) : IPayrollCountryRule
{
    public string CountryCode { get; } = countryCode;
    public IReadOnlyList<StatutoryLine> CalculateStatutory(PayrollCalculationContext context) => [];
    public EndOfServiceResult CalculateEndOfService(EndOfServiceContext context) => new(0, 0, "No end-of-service rule configured.");
}
