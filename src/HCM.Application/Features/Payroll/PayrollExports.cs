using System.Globalization;
using System.Text;
using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Settings;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

public enum BankFileFormat { Generic = 0, WpsSif = 1, Neft = 2, Bacs = 3, Nacha = 4, SaudiWps = 5, Giro = 6 }

/// <summary>
/// Salary transfer file. WPS-SIF (UAE Wage Protection System): EDR line per employee + SCR control record.
/// NEFT (India): bulk upload CSV with IFSC. BACS (UK): bureau CSV with sort code and transaction code 99.
/// NACHA (US): ACH PPD credit file, 94-character records in blocks of 10. Saudi WPS (Mudad): salary breakdown per employee with IBAN.
/// GIRO (Singapore): bulk payment CSV with bank code and purpose SALA. Generic: CSV with IBAN/account.
/// Without an explicit format, the legal entity's setting applies, then the country's usual format.
/// </summary>
[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportBankFileQuery(Guid RunId, BankFileFormat? Format) : IQuery<FileDto>, IPayrollRunRequest;

internal sealed class ExportBankFileHandler(IReadStore db, IFieldEncryptor encryptor, ISettingsResolver settings, IClock clock) : IRequestHandler<ExportBankFileQuery, FileDto>
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public async Task<FileDto> Handle(ExportBankFileQuery q, CancellationToken ct)
    {
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.RunId, ct) ?? throw new NotFoundException("PayrollRun", q.RunId);
        if (run.RunStatus is not (PayrollRunStatus.Approved or PayrollRunStatus.Locked or PayrollRunStatus.Published))
            throw new DomainException("Bank files can only be generated for approved payroll.", "not_approved");
        var le = await db.Query<LegalEntity>().FirstAsync(l => l.Id == run.LegalEntityId, ct);
        var cfg = await settings.GetAsync<PayrollSettings>("payroll.general", new SettingContext(le.CountryCode, le.Id), ct);
        var format = q.Format ?? cfg.BankFileFormat switch
        {
            "wps-sif" => BankFileFormat.WpsSif, "neft" => BankFileFormat.Neft, "bacs" => BankFileFormat.Bacs, "nacha" => BankFileFormat.Nacha,
            "saudi-wps" => BankFileFormat.SaudiWps, "giro" => BankFileFormat.Giro, "generic" => BankFileFormat.Generic, _ => DefaultFor(le.CountryCode)
        };
        var slips = await db.Query<Payslip>().Include(p => p.Lines).Where(p => p.PayrollRunId == run.Id && !p.IsOnHold && p.NetPay > 0).OrderBy(p => p.EmployeeNumber).ToListAsync(ct);
        return format switch
        {
            BankFileFormat.WpsSif => await WpsAsync(run, le, slips, ct),
            BankFileFormat.Neft => Neft(run, slips),
            BankFileFormat.Bacs => Bacs(run, slips),
            BankFileFormat.Nacha => Nacha(run, le, slips),
            BankFileFormat.SaudiWps => await SaudiWpsAsync(run, le, slips, ct),
            BankFileFormat.Giro => Giro(run, slips),
            _ => Generic(run, slips)
        };
    }

    public static BankFileFormat DefaultFor(string countryCode) => countryCode switch
    {
        "AE" => BankFileFormat.WpsSif, "IN" => BankFileFormat.Neft, "GB" => BankFileFormat.Bacs, "US" => BankFileFormat.Nacha,
        "SA" => BankFileFormat.SaudiWps, "SG" => BankFileFormat.Giro, _ => BankFileFormat.Generic
    };

    private static string Digits(string? v) => new((v ?? "").Where(char.IsDigit).ToArray());

    /// <summary>UK BACS bureau CSV: sort code, account number, account name (18), amount, reference (18), transaction code 99 (credit).</summary>
    private FileDto Bacs(PayrollRun run, List<Payslip> slips)
    {
        var sb = new StringBuilder("Sort Code,Account Number,Account Name,Amount,Reference,Transaction Code\r\n");
        foreach (var s in slips)
        {
            var sort = Digits(s.RoutingCode);
            var account = Digits(encryptor.SafeDecrypt(s.BankAccount));
            if (sort.Length != 6 || account.Length is < 6 or > 8)
                throw new DomainException($"{s.EmployeeName} ({s.EmployeeNumber}) needs a 6-digit sort code and an account number of up to 8 digits for BACS.", "bank_details_invalid");
            sb.Append($"{sort[..2]}-{sort[2..4]}-{sort[4..]}").Append(',').Append(account.PadLeft(8, '0')).Append(',')
              .Append(Csv(Fit(s.EmployeeName.ToUpperInvariant(), 18))).Append(',').Append(s.NetPay.ToString("0.00", Inv)).Append(',')
              .Append(Csv(Fit($"SALARY {run.Month:00}{run.Year % 100:00} {s.EmployeeNumber}", 18))).Append(",99\r\n");
        }
        return new FileDto(Encoding.ASCII.GetBytes(sb.ToString()), "text/csv", $"bacs-{run.Year}-{run.Month:00}.csv");
    }

    /// <summary>
    /// US NACHA ACH file with one PPD batch of credits (transaction code 22, checking). Needs the payer bank's routing number
    /// (legal entity → payer routing code) and the company ID (employer bank ID, or the EIN from the tax number).
    /// </summary>
    private FileDto Nacha(PayrollRun run, LegalEntity le, List<Payslip> slips)
    {
        var origin = Digits(le.PayerBankRoutingCode);
        if (origin.Length != 9) throw new DomainException("Set the payer bank's 9-digit ABA routing number on the legal entity first.", "payer_routing_missing");
        var companyId = Digits(le.EmployerBankId ?? le.TaxNumber);
        if (companyId.Length is < 9 or > 10) throw new DomainException("Set the company's EIN (tax number) or ACH company ID on the legal entity first.", "company_id_missing");
        var now = clock.UtcNow;
        string F(string v, int len) => Fit(v.ToUpperInvariant(), len).PadRight(len);
        var lines = new List<string>
        {
            // File header
            "101" + (" " + origin) + (origin.PadLeft(10)) + now.ToString("yyMMddHHmm", Inv) + "A094101" + F("PAYER BANK", 23) + F(le.Name, 23) + F($"PR{run.Year}{run.Month:00}", 8),
            // Batch header: 220 = credits only, PPD, effective entry date = pay date
            "5220" + F(le.Name, 16) + F("", 20) + companyId.PadLeft(10, '1')[^10..] + "PPD" + F("PAYROLL", 10) + F($"{run.Month:00}/{run.Year % 100:00}", 6)
                + run.PayDate.ToString("yyMMdd", Inv) + "   " + "1" + origin[..8] + "0000001"
        };
        long hash = 0;
        decimal total = 0;
        var seq = 0;
        foreach (var s in slips)
        {
            var rdfi = Digits(s.RoutingCode);
            if (rdfi.Length != 9) throw new DomainException($"{s.EmployeeName} ({s.EmployeeNumber}) needs a 9-digit ABA routing number for ACH.", "bank_details_invalid");
            var account = Digits(encryptor.SafeDecrypt(s.BankAccount));
            if (account.Length is 0 or > 17) throw new DomainException($"{s.EmployeeName} ({s.EmployeeNumber}) has no valid account number for ACH.", "bank_details_invalid");
            var cents = (long)Math.Round(s.NetPay * 100m, 0, MidpointRounding.AwayFromZero);
            hash += long.Parse(rdfi[..8], Inv);
            total += s.NetPay;
            seq++;
            lines.Add("622" + rdfi + account.PadRight(17) + cents.ToString("D10", Inv) + F(s.EmployeeNumber, 15) + F(s.EmployeeName, 22) + "  " + "0" + origin[..8] + seq.ToString("D7", Inv));
        }
        var totalCents = (long)Math.Round(total * 100m, 0, MidpointRounding.AwayFromZero);
        var hash10 = (hash % 10_000_000_000L).ToString("D10", Inv);
        lines.Add("8220" + seq.ToString("D6", Inv) + hash10 + new string('0', 12) + totalCents.ToString("D12", Inv) + companyId.PadLeft(10, '1')[^10..] + new string(' ', 19) + new string(' ', 6) + origin[..8] + "0000001");
        var records = lines.Count + 1;
        var blocks = (records + 9) / 10;
        lines.Add("9000001" + blocks.ToString("D6", Inv) + seq.ToString("D8", Inv) + hash10 + new string('0', 12) + totalCents.ToString("D12", Inv) + new string(' ', 39));
        while (lines.Count % 10 != 0) lines.Add(new string('9', 94));
        var bad = lines.FirstOrDefault(l => l.Length != 94);
        if (bad is not null) throw new InvalidOperationException($"NACHA record has {bad.Length} characters: {bad[..Math.Min(10, bad.Length)]}…");
        return new FileDto(Encoding.ASCII.GetBytes(string.Join("\r\n", lines) + "\r\n"), "text/plain", $"ach-{run.Year}-{run.Month:00}.txt");
    }

    /// <summary>Saudi WPS payroll file (Mudad format): employee ID (Iqama / national ID), name, bank, IBAN, basic, housing, other earnings, deductions, net.</summary>
    private async Task<FileDto> SaudiWpsAsync(PayrollRun run, LegalEntity le, List<Payslip> slips, CancellationToken ct)
    {
        var ids = slips.Select(s => s.EmployeeId).ToList();
        var nationalIds = (await db.Query<Employee>().Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.NationalIdNumber, e.SocialSecurityNumber }).ToListAsync(ct))
            .ToDictionary(e => e.Id, e => NullIfEmpty(encryptor.SafeDecrypt(e.NationalIdNumber)) ?? NullIfEmpty(encryptor.SafeDecrypt(e.SocialSecurityNumber)));
        var sb = new StringBuilder("Employee ID,Employee Name,Bank Code,IBAN,Basic Salary,Housing Allowance,Other Earnings,Deductions,Net Salary,Payment Month\r\n");
        foreach (var s in slips)
        {
            if (string.IsNullOrWhiteSpace(s.Iban) || !s.Iban.StartsWith("SA", StringComparison.OrdinalIgnoreCase))
                throw new DomainException($"{s.EmployeeName} ({s.EmployeeNumber}) needs a Saudi IBAN for WPS.", "bank_details_invalid");
            var earnings = s.Lines.Where(l => l.Type == PayComponentType.Earning).ToList();
            var basic = earnings.Where(l => l.ComponentCode == "BASIC").Sum(l => l.Amount);
            var housing = earnings.Where(l => l.ComponentCode.StartsWith("HOUSING", StringComparison.OrdinalIgnoreCase) || l.ComponentCode == "HRA").Sum(l => l.Amount);
            var other = earnings.Sum(l => l.Amount) - basic - housing;
            var deductions = s.Lines.Where(l => l.Type == PayComponentType.Deduction).Sum(l => l.Amount);
            sb.Append(Csv(nationalIds.GetValueOrDefault(s.EmployeeId) ?? s.EmployeeNumber)).Append(',').Append(Csv(s.EmployeeName)).Append(',')
              .Append(Csv(s.Iban.Length >= 6 ? s.Iban.Substring(4, 2) : "")).Append(',').Append(Csv(s.Iban.Replace(" ", ""))).Append(',')
              .Append(basic.ToString("0.00", Inv)).Append(',').Append(housing.ToString("0.00", Inv)).Append(',').Append(other.ToString("0.00", Inv)).Append(',')
              .Append(deductions.ToString("0.00", Inv)).Append(',').Append(s.NetPay.ToString("0.00", Inv)).Append(',').Append($"{run.Year}-{run.Month:00}").Append("\r\n");
        }
        return new FileDto(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"wps-sa-{le.Code}-{run.Year}-{run.Month:00}.csv");
    }

    /// <summary>Singapore GIRO bulk payment CSV: bank code, account number, name, amount, purpose code SALA, reference.</summary>
    private FileDto Giro(PayrollRun run, List<Payslip> slips)
    {
        var sb = new StringBuilder("Receiving Bank Code,Account Number,Account Name,Amount,Currency,Purpose Code,Reference,Value Date\r\n");
        foreach (var s in slips)
            sb.Append(Csv(s.RoutingCode ?? "")).Append(',').Append(Csv(Digits(encryptor.SafeDecrypt(s.BankAccount)))).Append(',').Append(Csv(Fit(s.EmployeeName, 35))).Append(',')
              .Append(s.NetPay.ToString("0.00", Inv)).Append(',').Append(run.Currency).Append(",SALA,").Append(Csv(Fit($"SAL {run.Month:00}/{run.Year} {s.EmployeeNumber}", 35))).Append(',')
              .Append(run.PayDate.ToString("yyyyMMdd", Inv)).Append("\r\n");
        return new FileDto(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"giro-{run.Year}-{run.Month:00}.csv");
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string Fit(string v, int max)
    {
        var ascii = new string(v.Normalize(NormalizationForm.FormD).Where(c => c < 128 && c >= 32).ToArray());
        return ascii.Length <= max ? ascii : ascii[..max];
    }

    private async Task<FileDto> WpsAsync(PayrollRun run, LegalEntity le, List<Payslip> slips, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(le.EmployerBankId)) throw new DomainException("Set the employer MOL establishment ID on the legal entity first.", "employer_id_missing");
        var ids = slips.Select(s => s.EmployeeId).ToList();
        var personIds = await db.Query<Employee>().Where(e => ids.Contains(e.Id)).Select(e => new { e.Id, e.SocialSecurityNumber, e.CustomFieldsJson }).ToListAsync(ct);
        var fixedCodes = await db.Query<PayComponent>().Where(c => c.IsRecurring).Select(c => c.Code).ToListAsync(ct);
        var sb = new StringBuilder();
        var days = run.PeriodEnd.DayNumber - run.PeriodStart.DayNumber + 1;
        decimal total = 0;
        foreach (var s in slips)
        {
            var person = personIds.First(p => p.Id == s.EmployeeId);
            var molId = MolPersonId(person.CustomFieldsJson) ?? NullIfEmpty(encryptor.SafeDecrypt(person.SocialSecurityNumber)) ?? s.EmployeeNumber;
            var fixedPay = s.Lines.Where(l => l.Type == PayComponentType.Earning && fixedCodes.Contains(l.ComponentCode)).Sum(l => l.Amount)
                           - s.Lines.Where(l => l.Type == PayComponentType.Deduction).Sum(l => l.Amount);
            var variable = s.NetPay - fixedPay;
            if (fixedPay < 0) { variable += fixedPay; fixedPay = 0; }
            if (variable < 0) { fixedPay += variable; variable = 0; }
            var account = !string.IsNullOrEmpty(s.Iban) ? s.Iban : encryptor.SafeDecrypt(s.BankAccount);
            sb.Append("EDR,").Append(molId.PadLeft(14, '0')).Append(',').Append(s.RoutingCode ?? "").Append(',').Append(account).Append(',')
              .Append(run.PeriodStart.ToString("yyyy-MM-dd", Inv)).Append(',').Append(run.PeriodEnd.ToString("yyyy-MM-dd", Inv)).Append(',')
              .Append(days).Append(',').Append(fixedPay.ToString("0.00", Inv)).Append(',').Append(variable.ToString("0.00", Inv)).Append(',')
              .Append(s.LopDays.ToString("0", Inv)).Append("\r\n");
            total += s.NetPay;
        }
        var now = clock.UtcNow;
        sb.Append("SCR,").Append(le.EmployerBankId!.PadLeft(13, '0')).Append(',').Append(le.PayerBankRoutingCode ?? "").Append(',')
          .Append(now.ToString("yyyy-MM-dd", Inv)).Append(',').Append(now.ToString("HHmm", Inv)).Append(',').Append($"{run.Month:00}{run.Year}").Append(',')
          .Append(slips.Count).Append(',').Append(total.ToString("0.00", Inv)).Append(',').Append(run.Currency).Append(',').Append($"PAYROLL{run.Year}{run.Month:00}").Append("\r\n");
        var fileName = $"{le.EmployerBankId!.PadLeft(13, '0')}{now:yyMMddHHmmss}.SIF";
        return new FileDto(Encoding.ASCII.GetBytes(sb.ToString()), "text/plain", fileName);
    }

    private static string? MolPersonId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            return doc.RootElement.TryGetProperty("molPersonId", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private FileDto Neft(PayrollRun run, List<Payslip> slips)
    {
        var sb = new StringBuilder("Beneficiary Name,Beneficiary Account Number,IFSC,Transaction Type,Amount,Currency,Narration,Value Date\r\n");
        foreach (var s in slips)
        {
            sb.Append(Csv(s.EmployeeName)).Append(',').Append(Csv(encryptor.SafeDecrypt(s.BankAccount))).Append(',').Append(Csv(s.RoutingCode ?? "")).Append(",N,")
              .Append(s.NetPay.ToString("0.00", Inv)).Append(',').Append(run.Currency).Append(',').Append(Csv($"SALARY {run.Month:00}/{run.Year} {s.EmployeeNumber}")).Append(',')
              .Append(run.PayDate.ToString("dd/MM/yyyy", Inv)).Append("\r\n");
        }
        return new FileDto(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"neft-{run.Year}-{run.Month:00}.csv");
    }

    private FileDto Generic(PayrollRun run, List<Payslip> slips)
    {
        var sb = new StringBuilder("EmployeeNumber,EmployeeName,BankName,AccountNumber,IBAN,RoutingCode,Amount,Currency,Reference\r\n");
        foreach (var s in slips)
            sb.Append(Csv(s.EmployeeNumber)).Append(',').Append(Csv(s.EmployeeName)).Append(',').Append(Csv(s.BankName ?? "")).Append(',')
              .Append(Csv(encryptor.SafeDecrypt(s.BankAccount))).Append(',').Append(Csv(s.Iban ?? "")).Append(',').Append(Csv(s.RoutingCode ?? "")).Append(',')
              .Append(s.NetPay.ToString("0.00", Inv)).Append(',').Append(run.Currency).Append(',').Append(Csv($"SAL{run.Year}{run.Month:00}-{s.EmployeeNumber}")).Append("\r\n");
        return new FileDto(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"bank-transfer-{run.Year}-{run.Month:00}.csv");
    }

    internal static string Csv(string value)
    {
        // Neutralise spreadsheet formula injection and quote when needed.
        if (value.Length > 0 && "=+-@".Contains(value[0])) value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}

/// <summary>Payroll register: one row per employee, one column per component.</summary>
[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportPayrollRegisterQuery(Guid RunId, string Format = "xlsx") : IQuery<FileDto>, IPayrollRunRequest;

internal sealed class ExportPayrollRegisterHandler(IReadStore db, ISpreadsheetService sheets, Common.Security.IAccessService access) : IRequestHandler<ExportPayrollRegisterQuery, FileDto>
{
    public async Task<FileDto> Handle(ExportPayrollRegisterQuery q, CancellationToken ct)
    {
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.RunId, ct) ?? throw new NotFoundException("PayrollRun", q.RunId);
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.View, ct);
        var slips = await db.Query<Payslip>().Include(p => p.Lines).Where(p => p.PayrollRunId == run.Id && scoped.Contains(p.EmployeeId)).OrderBy(p => p.EmployeeNumber).ToListAsync(ct);
        var departments = await db.Query<Department>().ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var columns = slips.SelectMany(s => s.Lines).GroupBy(l => new { l.ComponentCode, l.Type })
            .Select(g => new { g.Key.ComponentCode, g.Key.Type, Name = g.First().ComponentName, Order = g.Min(x => x.Order) })
            .OrderBy(c => c.Type).ThenBy(c => c.Order).ToList();
        var headers = new List<string> { "Employee #", "Name", "Department", "Paid days", "LOP days", "OT hours" };
        headers.AddRange(columns.Select(c => $"{c.Name} ({c.Type})"));
        headers.AddRange(["Gross", "Deductions", "Employer cost", "Net pay", "On hold", "Warnings"]);
        var rows = slips.Select(s =>
        {
            var row = new List<object?> { s.EmployeeNumber, s.EmployeeName, s.DepartmentId is { } d ? departments.GetValueOrDefault(d) : null, s.PaidDays, s.LopDays, s.OvertimeHours };
            row.AddRange(columns.Select(c => (object?)s.Lines.Where(l => l.ComponentCode == c.ComponentCode && l.Type == c.Type).Sum(l => l.Amount)));
            row.AddRange([s.GrossEarnings, s.TotalDeductions, s.EmployerContributions, s.NetPay, s.IsOnHold ? "Yes" : "No", s.Warnings]);
            return (IReadOnlyList<object?>)row;
        }).ToList();
        var name = $"payroll-register-{run.Year}-{run.Month:00}";
        return q.Format.Equals("csv", StringComparison.OrdinalIgnoreCase)
            ? new FileDto(sheets.ExportCsv(headers, rows), "text/csv", name + ".csv")
            : new FileDto(sheets.Export("Register", headers, rows, $"Payroll register {run.Year}-{run.Month:00}"), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
    }
}

/// <summary>GL journal: debits per expense account/cost center, credits to net-pay payable and deduction liabilities.</summary>
[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportPayrollJournalQuery(Guid RunId, string SalaryPayableAccount = "2100", string DefaultExpenseAccount = "6000", string DefaultLiabilityAccount = "2200")
    : IQuery<FileDto>, IPayrollRunRequest;

internal sealed class ExportPayrollJournalHandler(IReadStore db, ISpreadsheetService sheets) : IRequestHandler<ExportPayrollJournalQuery, FileDto>
{
    public async Task<FileDto> Handle(ExportPayrollJournalQuery q, CancellationToken ct)
    {
        var run = await db.Query<PayrollRun>().FirstOrDefaultAsync(r => r.Id == q.RunId, ct) ?? throw new NotFoundException("PayrollRun", q.RunId);
        var slips = await db.Query<Payslip>().Include(p => p.Lines).Where(p => p.PayrollRunId == run.Id && !p.IsOnHold).ToListAsync(ct);
        var costCenters = await db.Query<CostCenter>().ToDictionaryAsync(c => c.Id, c => c.Code, ct);
        var entries = new List<(string Account, string? CostCenter, string Description, decimal Debit, decimal Credit)>();
        var lines = slips.SelectMany(s => s.Lines.Select(l => (Slip: s, Line: l))).ToList();
        foreach (var g in lines.Where(x => x.Line.Type is PayComponentType.Earning or PayComponentType.EmployerContribution)
                     .GroupBy(x => (Account: x.Line.GlAccount ?? q.DefaultExpenseAccount, Cc: x.Slip.CostCenterId, x.Line.ComponentCode)))
            entries.Add((g.Key.Account, g.Key.Cc is { } cc ? costCenters.GetValueOrDefault(cc) : null, g.Key.ComponentCode, g.Sum(x => x.Line.Amount), 0));
        foreach (var g in lines.Where(x => x.Line.Type == PayComponentType.Deduction).GroupBy(x => (Account: x.Line.GlAccount ?? q.DefaultLiabilityAccount, x.Line.ComponentCode)))
            entries.Add((g.Key.Account, null, g.Key.ComponentCode, 0, g.Sum(x => x.Line.Amount)));
        foreach (var g in lines.Where(x => x.Line.Type == PayComponentType.EmployerContribution).GroupBy(x => x.Line.ComponentCode))
            entries.Add((q.DefaultLiabilityAccount, null, $"{g.Key} payable", 0, g.Sum(x => x.Line.Amount)));
        entries.Add((q.SalaryPayableAccount, null, "Net salaries payable", 0, slips.Sum(s => s.NetPay)));
        var debit = entries.Sum(e => e.Debit);
        var credit = entries.Sum(e => e.Credit);
        if (Math.Abs(debit - credit) > 0.01m) entries.Add((q.SalaryPayableAccount, null, "Rounding", debit < credit ? credit - debit : 0, debit > credit ? debit - credit : 0));
        var headers = new[] { "Date", "Account", "Cost center", "Description", "Debit", "Credit", "Currency", "Reference" };
        var rows = entries.Select(e => (IReadOnlyList<object?>)[run.PayDate.ToString("yyyy-MM-dd"), e.Account, e.CostCenter, e.Description, e.Debit, e.Credit, run.Currency, $"PR-{run.Year}{run.Month:00}"]).ToList();
        return new FileDto(sheets.ExportCsv(headers, rows), "text/csv", $"payroll-journal-{run.Year}-{run.Month:00}.csv");
    }
}
