using System.Globalization;
using System.Text;
using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

public sealed record StatutoryReturnInfo(string Kind, string Name, string Description);

/// <summary>Monthly statutory returns and contribution files a payroll run can produce, by the legal entity's country.</summary>
public static class StatutoryReturns
{
    public static readonly IReadOnlyDictionary<string, StatutoryReturnInfo[]> ByCountry = new Dictionary<string, StatutoryReturnInfo[]>
    {
        ["IN"] =
        [
            new("epf-ecr", "EPF ECR", "Electronic challan-cum-return text file for the EPFO portal (UAN, wages, EPF/EPS shares, NCP days)."),
            new("esi", "ESI contribution", "Monthly contribution upload for the ESIC portal (IP number, days, wages)."),
            new("pt", "Professional tax", "Professional tax deducted, by state."),
            new("tds", "TDS (salary)", "Tax deducted under section 192 with PAN, for the quarterly 24Q return.")
        ],
        ["SA"] = [new("gosi", "GOSI contributions", "Contribution wage, annuities, SANED and occupational hazards per employee.")],
        ["SG"] = [new("cpf", "CPF contributions", "Ordinary and additional wages, employee and employer CPF, with the SDL total.")],
        ["GB"] = [new("fps", "FPS data", "Full Payment Submission data for RTI: pay and deductions this period and year to date.")],
        ["US"] = [new("payroll-tax", "Payroll tax summary", "Federal and state withholding, Social Security, Medicare and FUTA per employee (Form 941 / state returns).")],
        ["AE"] = [new("gpssa", "GPSSA contributions", "Pension contribution salary and employee/employer shares for UAE and GCC nationals.")]
    };
}

[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record ListStatutoryReturnsQuery(Guid RunId) : IQuery<IReadOnlyList<StatutoryReturnInfo>>, IPayrollRunRequest;

internal sealed class ListStatutoryReturnsHandler(IReadStore db) : IRequestHandler<ListStatutoryReturnsQuery, IReadOnlyList<StatutoryReturnInfo>>
{
    public async Task<IReadOnlyList<StatutoryReturnInfo>> Handle(ListStatutoryReturnsQuery q, CancellationToken ct)
    {
        var country = await (from r in db.Query<PayrollRun>() join l in db.Query<LegalEntity>() on r.LegalEntityId equals l.Id where r.Id == q.RunId select l.CountryCode).FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("PayrollRun", q.RunId);
        return StatutoryReturns.ByCountry.GetValueOrDefault(country) ?? [];
    }
}

[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportStatutoryReturnQuery(Guid RunId, string Kind) : IQuery<FileDto>, IPayrollRunRequest;

internal sealed class ExportStatutoryReturnHandler(IReadStore db, IFieldEncryptor encryptor, ISpreadsheetService sheets, IPayrollCountryRuleRegistry rules) : IRequestHandler<ExportStatutoryReturnQuery, FileDto>
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed record Person(Guid Id, string? NationalId, string? TaxId, string? SocialSecurity, string? Nationality, string? State, string CustomFieldsJson);

    public async Task<FileDto> Handle(ExportStatutoryReturnQuery q, CancellationToken ct)
    {
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.RunId, ct) ?? throw new NotFoundException("PayrollRun", q.RunId);
        if (run.RunStatus is not (PayrollRunStatus.Approved or PayrollRunStatus.Locked or PayrollRunStatus.Published))
            throw new DomainException("Statutory returns can only be produced for approved payroll.", "not_approved");
        var le = await db.Query<LegalEntity>().FirstAsync(l => l.Id == run.LegalEntityId, ct);
        var kind = q.Kind.ToLowerInvariant();
        if (!(StatutoryReturns.ByCountry.GetValueOrDefault(le.CountryCode) ?? []).Any(r => r.Kind == kind))
            throw new DomainException($"'{q.Kind}' is not a return for {le.CountryCode} payroll.", "unknown_return");

        var slips = await db.Query<Payslip>().Include(p => p.Lines).Where(p => p.PayrollRunId == run.Id && !p.IsOnHold).OrderBy(p => p.EmployeeNumber).ToListAsync(ct);
        var ids = slips.Select(s => s.EmployeeId).ToList();
        var people = (await db.Query<Employee>().Where(e => ids.Contains(e.Id))
                .Select(e => new { e.Id, e.NationalIdNumber, e.TaxIdNumber, e.SocialSecurityNumber, e.Nationality, e.HomeAddress, e.CustomFieldsJson }).ToListAsync(ct))
            .ToDictionary(e => e.Id, e => new Person(e.Id, Plain(e.NationalIdNumber), Plain(e.TaxIdNumber), Plain(e.SocialSecurityNumber), e.Nationality, e.HomeAddress?.State, e.CustomFieldsJson ?? "{}"));
        var components = await db.Query<PayComponent>().Select(c => new { c.Code, c.CountsForSocialSecurity, c.IsRecurring }).ToListAsync(ct);
        var socialCodes = components.Where(c => c.CountsForSocialSecurity).Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var recurringCodes = components.Where(c => c.IsRecurring).Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = $"{kind}-{le.Code}-{run.Year}-{run.Month:00}";

        return kind switch
        {
            "epf-ecr" => EpfEcr(slips, people, socialCodes, name),
            "esi" => Csv(name, ["IP Number", "IP Name", "No of Days", "Total Monthly Wages", "Reason Code", "Last Working Day", "Employee Contribution", "Employer Contribution"],
                slips.Where(s => Amount(s, "ESI_EE") > 0).Select(s => Row(Custom(people[s.EmployeeId], "esiNumber") ?? people[s.EmployeeId].SocialSecurity ?? s.EmployeeNumber, s.EmployeeName,
                    Math.Round(s.PaidDays, 0), s.GrossEarnings, 0, "", Amount(s, "ESI_EE"), Amount(s, "ESI_ER")))),
            "pt" => Csv(name, ["Employee #", "Name", "State", "Gross", "Professional Tax"],
                slips.Where(s => Amount(s, "PT") > 0).OrderBy(s => people[s.EmployeeId].State).Select(s => Row(s.EmployeeNumber, s.EmployeeName, people[s.EmployeeId].State, s.GrossEarnings, Amount(s, "PT")))),
            "tds" => Csv(name, ["PAN", "Employee #", "Name", "Taxable Paid", "TDS Deducted", "Date of Payment", "Section"],
                slips.Where(s => Amount(s, "TDS") > 0).Select(s => Row(people[s.EmployeeId].TaxId ?? "PANNOTAVBL", s.EmployeeNumber, s.EmployeeName,
                    s.Lines.Where(l => l.Type == PayComponentType.Earning && l.IsTaxable).Sum(l => l.Amount), Amount(s, "TDS"), run.PayDate.ToString("dd/MM/yyyy", Inv), "192"))),
            "gosi" => Csv(name, ["ID Number", "Name", "Nationality", "Contribution Wage", "Annuities (Employee)", "Annuities (Employer)", "SANED (Employee)", "SANED (Employer)", "Occupational Hazards (Employer)", "Total"],
                slips.Select(s => Row(people[s.EmployeeId].NationalId ?? s.EmployeeNumber, s.EmployeeName, people[s.EmployeeId].Nationality, Social(s, socialCodes),
                    Amount(s, "GOSI_ANN_EE"), Amount(s, "GOSI_ANN_ER"), Amount(s, "GOSI_SANED_EE"), Amount(s, "GOSI_SANED_ER"), Amount(s, "GOSI_OH_ER"),
                    Amount(s, "GOSI_ANN_EE", "GOSI_ANN_ER", "GOSI_SANED_EE", "GOSI_SANED_ER", "GOSI_OH_ER")))),
            "cpf" => Cpf(slips, people, recurringCodes, name),
            "fps" => await FpsAsync(run, le, slips, people, name, ct),
            "payroll-tax" => Csv(name, ["SSN", "Employee #", "Name", "State", "Wages", "Federal Income Tax", "Social Security (Employee)", "Social Security (Employer)",
                    "Medicare (Employee)", "Medicare (Employer)", "FUTA", "State Income Tax"],
                slips.Select(s => Row(people[s.EmployeeId].SocialSecurity, s.EmployeeNumber, s.EmployeeName, people[s.EmployeeId].State,
                    s.Lines.Where(l => l.Type == PayComponentType.Earning && l.IsTaxable).Sum(l => l.Amount), Amount(s, "FIT"), Amount(s, "SS_EE"), Amount(s, "SS_ER"),
                    Amount(s, "MEDICARE_EE"), Amount(s, "MEDICARE_ER"), Amount(s, "FUTA_ER"), Amount(s, "SIT")))),
            "gpssa" => Csv(name, ["Emirates ID", "Name", "Nationality", "Contribution Salary", "Employee Share", "Employer Share", "Total"],
                slips.Where(s => Amount(s, "GPSSA_EE", "GPSSA_ER") > 0).Select(s => Row(people[s.EmployeeId].NationalId ?? s.EmployeeNumber, s.EmployeeName, people[s.EmployeeId].Nationality,
                    Social(s, socialCodes), Amount(s, "GPSSA_EE"), Amount(s, "GPSSA_ER"), Amount(s, "GPSSA_EE", "GPSSA_ER")))),
            _ => throw new DomainException($"Unknown return '{q.Kind}'.", "unknown_return")
        };
    }

    private string? Plain(string? value) => string.IsNullOrWhiteSpace(value) ? null : encryptor.SafeDecrypt(value);

    private static decimal Amount(Payslip s, params string[] codes) => s.Lines.Where(l => codes.Contains(l.ComponentCode)).Sum(l => l.Amount);

    private static decimal Social(Payslip s, HashSet<string> socialCodes) =>
        s.Lines.Where(l => l.Type == PayComponentType.Earning && socialCodes.Contains(l.ComponentCode)).Sum(l => l.Amount);

    private static IReadOnlyList<object?> Row(params object?[] values) => values;

    private FileDto Csv(string name, string[] headers, IEnumerable<IReadOnlyList<object?>> rows) =>
        new(sheets.ExportCsv(headers, rows.ToList()), "text/csv", name + ".csv");

    private static string? Custom(Person p, string key)
    {
        try
        {
            using var doc = JsonDocument.Parse(p.CustomFieldsJson);
            return doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>EPFO ECR 2.0: one line per member, fields separated by #~#, no header.</summary>
    private static FileDto EpfEcr(List<Payslip> slips, Dictionary<Guid, Person> people, HashSet<string> socialCodes, string name)
    {
        var sb = new StringBuilder();
        foreach (var s in slips.Where(s => Amount(s, "PF_EE") > 0))
        {
            var p = people[s.EmployeeId];
            var epfWages = Math.Round(Amount(s, "PF_EE") / 0.12m, 0, MidpointRounding.AwayFromZero);
            var epsWages = Math.Min(epfWages, 15000m);
            var eps = Math.Round(epsWages * 0.0833m, 0, MidpointRounding.AwayFromZero);
            var diff = Amount(s, "PF_ER") - eps;
            static string N(decimal v) => Math.Round(v, 0, MidpointRounding.AwayFromZero).ToString("0", Inv);
            var fields = new[]
            {
                Custom(p, "uan") ?? p.SocialSecurity ?? s.EmployeeNumber, s.EmployeeName.ToUpperInvariant(), N(s.GrossEarnings), N(epfWages), N(epsWages), N(epsWages),
                N(Amount(s, "PF_EE")), N(eps), N(diff), N(s.LopDays), "0"
            };
            sb.Append(string.Join("#~#", fields)).Append("\r\n");
        }
        return new FileDto(Encoding.UTF8.GetBytes(sb.ToString()), "text/plain", name + ".txt");
    }

    /// <summary>CPF: ordinary wages are recurring earnings, additional wages the rest; SDL is totalled on the last row.</summary>
    private FileDto Cpf(List<Payslip> slips, Dictionary<Guid, Person> people, HashSet<string> recurringCodes, string name)
    {
        var rows = slips.Select(s =>
        {
            var earnings = s.Lines.Where(l => l.Type == PayComponentType.Earning).ToList();
            var ow = earnings.Where(l => recurringCodes.Contains(l.ComponentCode)).Sum(l => l.Amount);
            return Row(people[s.EmployeeId].NationalId ?? s.EmployeeNumber, s.EmployeeName, ow, earnings.Sum(l => l.Amount) - ow,
                Amount(s, "CPF_EE"), Amount(s, "CPF_ER"), Amount(s, "CPF_EE", "CPF_ER"), Amount(s, "SDL_ER"));
        }).ToList();
        rows.Add(Row("TOTAL", "", rows.Sum(r => (decimal)r[2]!), rows.Sum(r => (decimal)r[3]!), rows.Sum(r => (decimal)r[4]!), rows.Sum(r => (decimal)r[5]!),
            rows.Sum(r => (decimal)r[6]!), rows.Sum(r => (decimal)r[7]!)));
        return Csv(name, ["NRIC/FIN", "Name", "Ordinary Wages", "Additional Wages", "CPF (Employee)", "CPF (Employer)", "CPF Total", "SDL"], rows);
    }

    /// <summary>UK FPS data: this period and tax-year-to-date pay and tax, NI, loans and pension, with the tax code used.</summary>
    private async Task<FileDto> FpsAsync(PayrollRun run, LegalEntity le, List<Payslip> slips, Dictionary<Guid, Person> people, string name, CancellationToken ct)
    {
        var start = rules.Resolve(le.CountryCode)?.TaxYearStartMonth ?? 4;
        var taxYear = TaxYears.Of(start, new DateOnly(run.Year, run.Month, 1));
        var yearStart = new DateOnly(taxYear, start, 1);
        var ids = slips.Select(s => s.EmployeeId).ToList();
        var earlier = await (from p in db.Query<Payslip>()
                             join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                             where ids.Contains(p.EmployeeId) && r.LegalEntityId == le.Id && r.Id != run.Id && !p.IsOnHold
                                   && (r.RunStatus == PayrollRunStatus.Locked || r.RunStatus == PayrollRunStatus.Published)
                                   && r.PeriodStart >= yearStart && r.PeriodEnd < run.PeriodStart
                             select new { p.EmployeeId, Lines = p.Lines.Select(l => new { l.ComponentCode, l.Type, l.IsTaxable, l.Amount }) }).ToListAsync(ct);
        var codes = await db.Query<EmployeeTaxProfile>().Where(t => ids.Contains(t.EmployeeId) && t.TaxYear == taxYear).ToDictionaryAsync(t => t.EmployeeId, t => t.UkTaxCode, ct);
        var rows = slips.Select(s =>
        {
            var taxable = s.Lines.Where(l => l.Type == PayComponentType.Earning && l.IsTaxable).Sum(l => l.Amount);
            var prior = earlier.Where(e => e.EmployeeId == s.EmployeeId).SelectMany(e => e.Lines).ToList();
            var ytdTaxable = taxable + prior.Where(l => l.Type == PayComponentType.Earning && l.IsTaxable).Sum(l => l.Amount);
            var ytdTax = Amount(s, "PAYE") + prior.Where(l => l.ComponentCode == "PAYE").Sum(l => l.Amount);
            return Row(people[s.EmployeeId].SocialSecurity, s.EmployeeNumber, s.EmployeeName, codes.GetValueOrDefault(s.EmployeeId) ?? "1257L", s.GrossEarnings, taxable,
                Amount(s, "PAYE"), Amount(s, "NI_EE"), Amount(s, "NI_ER"), Amount(s, "SL"), Amount(s, "PGL"), Amount(s, "PENSION_EE"), Amount(s, "PENSION_ER"), ytdTaxable, ytdTax,
                run.PayDate.ToString("yyyy-MM-dd", Inv), $"M{(run.Year * 12 + run.Month) - (yearStart.Year * 12 + yearStart.Month) + 1}");
        });
        return Csv(name, ["NI Number", "Payroll ID", "Name", "Tax Code", "Gross Pay", "Taxable Pay", "Tax Deducted", "Employee NICs", "Employer NICs", "Student Loan", "Postgraduate Loan",
            "Pension (Employee)", "Pension (Employer)", "Taxable Pay YTD", "Tax YTD", "Payment Date", "Tax Period"], rows);
    }
}
