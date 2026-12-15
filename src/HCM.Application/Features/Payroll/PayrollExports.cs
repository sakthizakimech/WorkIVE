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

public enum BankFileFormat { Generic = 0, WpsSif = 1, Neft = 2 }

/// <summary>
/// Salary transfer file. WPS-SIF (UAE Wage Protection System): EDR line per employee + SCR control record.
/// NEFT (India): bulk upload CSV with IFSC. Generic: CSV with IBAN/account.
/// </summary>
[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportBankFileQuery(Guid RunId, BankFileFormat? Format) : IQuery<FileDto>;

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
        var format = q.Format ?? cfg.BankFileFormat switch { "wps-sif" => BankFileFormat.WpsSif, "neft" => BankFileFormat.Neft, _ => BankFileFormat.Generic };
        var slips = await db.Query<Payslip>().Include(p => p.Lines).Where(p => p.PayrollRunId == run.Id && !p.IsOnHold && p.NetPay > 0).OrderBy(p => p.EmployeeNumber).ToListAsync(ct);
        return format switch
        {
            BankFileFormat.WpsSif => await WpsAsync(run, le, slips, ct),
            BankFileFormat.Neft => Neft(run, slips),
            _ => Generic(run, slips)
        };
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
            var molId = MolPersonId(person.CustomFieldsJson) ?? person.SocialSecurityNumber ?? s.EmployeeNumber;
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
public sealed record ExportPayrollRegisterQuery(Guid RunId, string Format = "xlsx") : IQuery<FileDto>;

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
    : IQuery<FileDto>;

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
