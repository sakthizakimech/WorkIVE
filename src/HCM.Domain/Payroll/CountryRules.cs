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
    EmployeeTaxData? Tax = null,
    StatutoryProfile? Profile = null,
    IReadOnlyList<AbsenceSpan>? Absences = null,
    decimal? ContractualMonthlyGross = null,
    IReadOnlyList<IReadOnlyDictionary<string, decimal>>? EarlierPayslips = null)
{
    public EmployeeTaxData TaxData => Tax ?? EmployeeTaxData.Default;
    public StatutoryProfile StatutoryProfile => Profile ?? StatutoryProfile.Default;
    public IReadOnlyList<AbsenceSpan> AbsenceSpans => Absences ?? [];
    /// <summary>Earnings by component of each payslip already locked this tax year.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, decimal>> YearToDatePayslips => EarlierPayslips ?? [];

    /// <summary>Date the employee first joined the national social-security scheme: the recorded date, else the hire date.</summary>
    public DateOnly SchemeRegistrationDate => StatutoryProfile.PensionRegistrationDate ?? HireDate;
}

/// <summary>Per-employee statutory details that are not tax elections: scheme registration date and Singapore fund and pass.</summary>
public sealed record StatutoryProfile(DateOnly? PensionRegistrationDate, SgShgFund SgShgFund, SgPassType SgPassType)
{
    public static readonly StatutoryProfile Default = new(null, SgShgFund.None, SgPassType.None);
}

/// <summary>An approved leave request overlapping the period: its leave type code, whether the type is paid, and its dates and days.</summary>
public sealed record AbsenceSpan(string LeaveCode, bool IsPaid, DateOnly Start, DateOnly End, decimal Days);

/// <summary>Singapore Self-Help Group fund the employee contributes to through payroll (by community; employees may opt out).</summary>
public enum SgShgFund { None = 0, Cdac = 1, Mbmf = 2, Sinda = 3, Ecf = 4 }

/// <summary>Singapore status: permanent residents pay CPF whatever their nationality; S Pass and Work Permit holders attract the employer's foreign worker levy.</summary>
public enum SgPassType { None = 0, EmploymentPass = 1, SPass = 2, WorkPermit = 3, PermanentResident = 4 }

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

    /// <summary>What the rule could not work out for this employee (missing details or rates), shown on the payslip for payroll to check.</summary>
    IReadOnlyList<string> Warnings(PayrollCalculationContext context) => [];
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
