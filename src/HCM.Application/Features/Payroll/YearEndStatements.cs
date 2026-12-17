using System.Globalization;
using System.Net;
using System.Text;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Behaviors;
using HCM.Application.Common.Models;
using HCM.Application.Common.Security;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Organization;
using HCM.Domain.Payroll;
using HCM.Domain.Security;
using HCM.Domain.Tenancy;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Features.Payroll;

/// <summary>A labelled figure on a year-end statement (a W-2 box, a P60 line, a Form 16 row). Text values (tax code, state) use <see cref="Text"/>.</summary>
public sealed record YearEndBox(string Label, decimal? Amount, string? Text = null);

public sealed record YearEndStatement(
    Guid EmployeeId, string EmployeeNumber, string EmployeeName, string Kind, string Title, int TaxYear, string TaxYearLabel, DateOnly From, DateOnly To,
    string EmployerName, string? EmployerAddress, string? EmployerTaxReference, string Currency, int Periods,
    IReadOnlyList<YearEndBox> Identifiers, IReadOnlyList<YearEndBox> Boxes,
    IReadOnlyList<(string Name, decimal Amount)> Earnings, IReadOnlyList<(string Name, decimal Amount)> Deductions,
    IReadOnlyList<(string Name, decimal Amount)> EmployerContributions, decimal Gross, decimal IncomeTax, decimal Net, string? Note);

public sealed record YearEndRowDto(Guid EmployeeId, string EmployeeNumber, string EmployeeName, int Periods, string Currency, decimal Gross, decimal Tax, decimal Net);
public sealed record YearEndListDto(string Kind, string Title, int TaxYear, string TaxYearLabel, DateOnly From, DateOnly To, IReadOnlyList<YearEndRowDto> Rows);
public sealed record MyYearEndDto(int TaxYear, string TaxYearLabel, string Kind, string Title, int Periods, bool YearComplete);

/// <summary>Builds the annual statement each country expects from locked payroll: Form 16 (IN), P60 (GB), W-2 (US), IR8A (SG), salary certificate (AE, SA).</summary>
public sealed class YearEndBuilder(IReadStore db, IPayrollCountryRuleRegistry rules, IFieldEncryptor encryptor)
{
    private static readonly string[] IncomeTaxCodes = ["TDS", "PAYE", "FIT", "SIT"];

    public static (string Kind, string Title) KindFor(string country) => country switch
    {
        "IN" => ("form16", "Form 16 (Part B) – Salary and TDS statement"),
        "GB" => ("p60", "P60 End of Year Certificate"),
        "US" => ("w2", "Form W-2 Wage and Tax Statement"),
        "SG" => ("ir8a", "Form IR8A – Return of Employee's Remuneration"),
        _ => ("salary-certificate", "Annual salary certificate")
    };

    public (DateOnly From, DateOnly To, string Label) Period(string country, int taxYear)
    {
        var start = TaxYears.StartMonth(rules, country);
        var from = new DateOnly(taxYear, start, 1);
        return (from, from.AddMonths(12).AddDays(-1), TaxYears.Label(start, taxYear));
    }

    private sealed record Slip(Guid EmployeeId, string EmployeeNumber, string EmployeeName, string Currency, DateOnly PeriodStart, decimal Gross, decimal Net,
        List<PayslipLine> Lines);

    /// <summary>Payslips of locked or published runs for the entity in the tax year; <paramref name="publishedOnly"/> limits them to what employees can see.</summary>
    private async Task<List<Slip>> SlipsAsync(LegalEntity le, int taxYear, IReadOnlyCollection<Guid>? employeeIds, bool publishedOnly, CancellationToken ct)
    {
        var (from, to, _) = Period(le.CountryCode, taxYear);
        var runs = db.Query<PayrollRun>().Where(r => r.LegalEntityId == le.Id && r.PeriodStart >= from && r.PeriodStart <= to
            && (r.RunStatus == PayrollRunStatus.Published || (!publishedOnly && r.RunStatus == PayrollRunStatus.Locked)));
        var slips = db.Query<Payslip>().Include(p => p.Lines).Where(p => !p.IsOnHold);
        if (employeeIds is not null) slips = slips.Where(p => employeeIds.Contains(p.EmployeeId));
        var rows = await (from p in slips join r in runs on p.PayrollRunId equals r.Id select new { p, r.PeriodStart }).ToListAsync(ct);
        return rows.Select(x => new Slip(x.p.EmployeeId, x.p.EmployeeNumber, x.p.EmployeeName, x.p.Currency, x.PeriodStart, x.p.GrossEarnings, x.p.NetPay, x.p.Lines.ToList())).ToList();
    }

    public async Task<IReadOnlyList<YearEndStatement>> BuildAsync(Guid legalEntityId, int taxYear, IReadOnlyCollection<Guid>? employeeIds, bool publishedOnly, CancellationToken ct)
    {
        var le = await db.Query<LegalEntity>().FirstOrDefaultAsync(l => l.Id == legalEntityId, ct) ?? throw new NotFoundException("LegalEntity", legalEntityId);
        var slips = await SlipsAsync(le, taxYear, employeeIds, publishedOnly, ct);
        if (slips.Count == 0) return [];
        var ids = slips.Select(s => s.EmployeeId).Distinct().ToList();
        var people = await db.Query<Employee>().Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.NationalIdNumber, e.TaxIdNumber, e.SocialSecurityNumber, State = e.HomeAddress != null ? e.HomeAddress.State : null })
            .ToDictionaryAsync(e => e.Id, ct);
        var profiles = await db.Query<EmployeeTaxProfile>().Where(t => ids.Contains(t.EmployeeId) && t.TaxYear == taxYear).ToDictionaryAsync(t => t.EmployeeId, ct);
        var components = await db.Query<PayComponent>().Select(c => new { c.Code, c.IsRecurring }).ToListAsync(ct);
        var recurring = components.Where(c => c.IsRecurring).Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var statutoryJson = await db.Query<Country>().Where(c => c.Code == le.CountryCode).Select(c => c.StatutoryRulesJson).FirstOrDefaultAsync(ct) ?? "{}";
        var (from, to, label) = Period(le.CountryCode, taxYear);
        var (kind, title) = KindFor(le.CountryCode);

        return slips.GroupBy(s => s.EmployeeId).Select(g =>
        {
            var lines = g.SelectMany(s => s.Lines).ToList();
            decimal Sum(params string[] codes) => lines.Where(l => codes.Contains(l.ComponentCode, StringComparer.OrdinalIgnoreCase)).Sum(l => l.Amount);
            List<(string, decimal)> Totals(PayComponentType type) => lines.Where(l => l.Type == type)
                .GroupBy(l => (l.ComponentCode, l.ComponentName)).Select(x => (x.Key.ComponentName, x.Sum(l => l.Amount))).Where(x => x.Item2 != 0).ToList();
            var first = g.OrderByDescending(s => s.PeriodStart).First();
            var person = people.GetValueOrDefault(g.Key);
            string? Plain(string? v) => string.IsNullOrWhiteSpace(v) ? null : encryptor.SafeDecrypt(v);
            var taxable = lines.Where(l => l.Type == PayComponentType.Earning && l.IsTaxable).Sum(l => l.Amount);
            var gross = g.Sum(s => s.Gross);
            var identifiers = new List<YearEndBox>();
            var boxes = new List<YearEndBox>();
            string? note = null;
            switch (le.CountryCode)
            {
                case "IN":
                {
                    var profile = profiles.GetValueOrDefault(g.Key);
                    var regime = profile?.IndiaRegime ?? IndiaTaxRegime.New;
                    identifiers.Add(new("PAN", null, Plain(person?.TaxIdNumber) ?? "PANNOTAVBL"));
                    identifiers.Add(new("Tax regime", null, regime == IndiaTaxRegime.Old ? "Old regime" : "New regime (section 115BAC)"));
                    boxes.Add(new("Gross salary – section 17(1)", gross));
                    decimal tax;
                    if (regime == IndiaTaxRegime.Old)
                    {
                        var declared = profile?.DeclarationStatus == TaxDeclarationStatus.Verified ? profile.IndiaDeclarations() : new Dictionary<string, decimal>();
                        var (deductions, detail) = IndiaPayrollRule.OldRegimeDeductions(declared, Sum("BASIC"), Sum("HRA"));
                        var standard = IndiaPayrollRule.OldRegimeStandardDeduction(statutoryJson);
                        var pt = Sum("PT");
                        boxes.Add(new("Standard deduction – section 16(ia)", standard));
                        boxes.Add(new("Professional tax – section 16(iii)", pt));
                        boxes.Add(new("HRA exemption and Chapter VI-A deductions (verified)", deductions));
                        boxes.Add(new("Total taxable income", Math.Max(0, gross - standard - pt - deductions)));
                        tax = IndiaPayrollRule.OldRegimeTax(gross - pt, deductions, statutoryJson);
                        note = $"Deductions: {detail}.";
                    }
                    else
                    {
                        var standard = IndiaPayrollRule.NewRegimeStandardDeduction(statutoryJson);
                        boxes.Add(new("Standard deduction – section 16(ia)", standard));
                        boxes.Add(new("Total taxable income", Math.Max(0, gross - standard)));
                        tax = IndiaPayrollRule.NewRegimeTax(gross, statutoryJson);
                    }
                    var tds = Sum("TDS");
                    boxes.Add(new("Tax on total income (including cess, after rebate)", tax));
                    boxes.Add(new("Tax deducted at source – section 192", tds));
                    boxes.Add(new(tax >= tds ? "Tax payable" : "Tax refundable", Math.Abs(tax - tds)));
                    boxes.Add(new("Employee provident fund (counts under 80C)", Sum("PF_EE")));
                    break;
                }
                case "GB":
                    identifiers.Add(new("National Insurance number", null, Plain(person?.SocialSecurityNumber) ?? "—"));
                    identifiers.Add(new("Final tax code", null, profiles.GetValueOrDefault(g.Key)?.UkTaxCode ?? "1257L"));
                    boxes.Add(new("Pay in this employment", taxable));
                    boxes.Add(new("Tax deducted in this employment", Sum("PAYE")));
                    boxes.Add(new("Employee's National Insurance contributions", Sum("NI_EE")));
                    boxes.Add(new("Employer's National Insurance contributions", Sum("NI_ER")));
                    boxes.Add(new("Student loan deductions", Sum("SL")));
                    boxes.Add(new("Postgraduate loan deductions", Sum("PGL")));
                    boxes.Add(new("Employee pension contributions", Sum("PENSION_EE")));
                    note = "Keep this certificate: you will need it to complete a tax return or claim a refund.";
                    break;
                case "US":
                {
                    var ssWages = Sum("SS_EE") > 0 ? Math.Round(Sum("SS_EE") / 0.062m, 2) : 0;
                    identifiers.Add(new("Employee's social security number", null, Plain(person?.SocialSecurityNumber) ?? "—"));
                    identifiers.Add(new("Employer identification number (EIN)", null, le.TaxNumber ?? "—"));
                    boxes.Add(new("Box 1 – Wages, tips, other compensation", taxable));
                    boxes.Add(new("Box 2 – Federal income tax withheld", Sum("FIT")));
                    boxes.Add(new("Box 3 – Social security wages", Math.Min(ssWages, taxable)));
                    boxes.Add(new("Box 4 – Social security tax withheld", Sum("SS_EE")));
                    boxes.Add(new("Box 5 – Medicare wages and tips", taxable));
                    boxes.Add(new("Box 6 – Medicare tax withheld", Sum("MEDICARE_EE")));
                    boxes.Add(new("Box 12 – Code D: elective deferrals to 401(k)", Sum("401K_EE", "PENSION_EE")));
                    boxes.Add(new("Box 15 – State", null, person?.State ?? "—"));
                    boxes.Add(new("Box 16 – State wages, tips, etc.", taxable));
                    boxes.Add(new("Box 17 – State income tax", Sum("SIT")));
                    break;
                }
                case "SG":
                {
                    var earnings = lines.Where(l => l.Type == PayComponentType.Earning).ToList();
                    var regular = earnings.Where(l => recurring.Contains(l.ComponentCode)).Sum(l => l.Amount);
                    identifiers.Add(new("NRIC / FIN", null, Plain(person?.NationalIdNumber) ?? "—"));
                    identifiers.Add(new("Employer tax reference", null, le.TaxNumber ?? "—"));
                    boxes.Add(new("d1. Gross salary, fees, leave pay, wages and overtime pay", regular));
                    boxes.Add(new("d2. Bonus (non-contractual and contractual)", earnings.Sum(l => l.Amount) - regular));
                    boxes.Add(new("d9. Total (d1 to d8)", earnings.Sum(l => l.Amount)));
                    boxes.Add(new("Employee's compulsory CPF contributions", Sum("CPF_EE")));
                    boxes.Add(new("Employer's CPF contributions (not taxable)", Sum("CPF_ER")));
                    break;
                }
                default:
                    identifiers.Add(new("National ID", null, Plain(person?.NationalIdNumber) ?? "—"));
                    boxes.Add(new("Total earnings", gross));
                    boxes.Add(new("Total deductions", lines.Where(l => l.Type == PayComponentType.Deduction).Sum(l => l.Amount)));
                    boxes.Add(new("Net salary paid", g.Sum(s => s.Net)));
                    boxes.Add(new(le.CountryCode == "SA" ? "GOSI contributions (employee)" : "Pension contributions (employee)", Sum("GOSI_ANN_EE", "GOSI_SANED_EE", "GPSSA_EE")));
                    boxes.Add(new(le.CountryCode == "SA" ? "GOSI contributions (employer)" : "Pension contributions (employer)", Sum("GOSI_ANN_ER", "GOSI_SANED_ER", "GOSI_OH_ER", "GPSSA_ER")));
                    note = "This certificate confirms the salary paid for the period shown. No personal income tax is withheld in this country.";
                    break;
            }
            return new YearEndStatement(g.Key, first.EmployeeNumber, first.EmployeeName, kind, title, taxYear, label, from, to, le.Name, le.Address?.Format(), le.TaxNumber,
                first.Currency, g.Count(), identifiers, boxes, Totals(PayComponentType.Earning), Totals(PayComponentType.Deduction), Totals(PayComponentType.EmployerContribution),
                gross, Sum(IncomeTaxCodes), g.Sum(s => s.Net), note);
        }).OrderBy(s => s.EmployeeNumber).ToList();
    }


    public static string Html(YearEndStatement s)
    {
        var inv = CultureInfo.InvariantCulture;
        string E(string? v) => WebUtility.HtmlEncode(v ?? "");
        string M(decimal v) => $"{s.Currency} {v.ToString("N2", inv)}";
        var sb = new StringBuilder();
        sb.Append("<table>")
          .Append($"<tr><th>Employer</th><td>{E(s.EmployerName)}</td></tr>")
          .Append(s.EmployerAddress is null ? "" : $"<tr><th>Address</th><td>{E(s.EmployerAddress)}</td></tr>")
          .Append(s.EmployerTaxReference is null ? "" : $"<tr><th>Employer tax reference</th><td>{E(s.EmployerTaxReference)}</td></tr>")
          .Append($"<tr><th>Employee</th><td>{E(s.EmployeeName)} ({E(s.EmployeeNumber)})</td></tr>");
        foreach (var i in s.Identifiers) sb.Append($"<tr><th>{E(i.Label)}</th><td>{E(i.Text)}</td></tr>");
        sb.Append($"<tr><th>Period</th><td>{s.From:dd MMM yyyy} – {s.To:dd MMM yyyy} ({s.Periods} pay periods)</td></tr></table>");
        sb.Append("<h3>Summary</h3><table>");
        foreach (var b in s.Boxes) sb.Append($"<tr><td>{E(b.Label)}</td><td><b>{(b.Amount is { } a ? M(a) : E(b.Text))}</b></td></tr>");
        sb.Append("</table>");
        void Section(string heading, IReadOnlyList<(string Name, decimal Amount)> items)
        {
            if (items.Count == 0) return;
            sb.Append($"<h3>{E(heading)}</h3><table>");
            foreach (var (name, amount) in items) sb.Append($"<tr><td>{E(name)}</td><td>{M(amount)}</td></tr>");
            sb.Append("</table>");
        }
        Section("Earnings for the year", s.Earnings);
        Section("Deductions for the year", s.Deductions);
        Section("Employer contributions", s.EmployerContributions);
        if (s.Note is not null) sb.Append($"<p><i>{E(s.Note)}</i></p>");
        return sb.ToString();
    }
}

internal static class YearEndFiles
{
    public static async Task<FileDto> PdfAsync(YearEndStatement s, IReadStore db, ITenantContext tenant, IPdfGenerator pdf, CancellationToken ct)
    {
        var t = await db.Query<Tenant>().FirstAsync(x => x.Id == tenant.RequireTenantId(), ct);
        var bytes = pdf.RenderDocument(new PdfDocumentModel(s.Title, $"Tax year {s.TaxYearLabel}", YearEndBuilder.Html(s), t.Branding.LogoUrl, t.Branding.PrimaryColor,
            "Generated from locked payroll. Figures cover pay periods processed by this employer only.", false));
        return new FileDto(bytes, "application/pdf", $"{s.Kind}-{s.EmployeeNumber}-{s.TaxYearLabel}.pdf");
    }

    /// <summary>The entity an employee was paid by in the tax year: the one of their latest payslip.</summary>
    public static async Task<Guid?> EntityOfAsync(IReadStore db, Guid employeeId, int taxYear, CancellationToken ct) =>
        await (from p in db.Query<Payslip>()
               join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
               where p.EmployeeId == employeeId && (r.Year == taxYear || r.Year == taxYear + 1)
               orderby r.PeriodStart descending
               select (Guid?)r.LegalEntityId).FirstOrDefaultAsync(ct);
}

[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record ListYearEndStatementsQuery(Guid LegalEntityId, int TaxYear) : IQuery<YearEndListDto>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

internal sealed class ListYearEndStatementsHandler(IReadStore db, YearEndBuilder builder, IAccessService access) : IRequestHandler<ListYearEndStatementsQuery, YearEndListDto>
{
    public async Task<YearEndListDto> Handle(ListYearEndStatementsQuery q, CancellationToken ct)
    {
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.View, ct);
        var statements = await builder.BuildAsync(q.LegalEntityId, q.TaxYear, await scoped.ToListAsync(ct), false, ct);
        var country = await db.Query<LegalEntity>().Where(l => l.Id == q.LegalEntityId).Select(l => l.CountryCode).FirstAsync(ct);
        var (kind, title) = YearEndBuilder.KindFor(country);
        var (from, to, label) = builder.Period(country, q.TaxYear);
        return new(kind, title, q.TaxYear, label, from, to,
            statements.Select(s => new YearEndRowDto(s.EmployeeId, s.EmployeeNumber, s.EmployeeName, s.Periods, s.Currency, s.Gross, s.IncomeTax, s.Net)).ToList());
    }
}

[RequirePermission(Permissions.Payroll.Export), RequireModule(Modules.Payroll)]
public sealed record ExportYearEndSummaryQuery(Guid LegalEntityId, int TaxYear) : IQuery<FileDto>, ILegalEntityRequest
{
    Guid? ILegalEntityRequest.TargetLegalEntityId => LegalEntityId;
}

internal sealed class ExportYearEndSummaryHandler(YearEndBuilder builder, IAccessService access, ISpreadsheetService sheets) : IRequestHandler<ExportYearEndSummaryQuery, FileDto>
{
    public async Task<FileDto> Handle(ExportYearEndSummaryQuery q, CancellationToken ct)
    {
        var scoped = await access.ScopedEmployeeIdsAsync(Permissions.Payroll.View, ct);
        var statements = await builder.BuildAsync(q.LegalEntityId, q.TaxYear, await scoped.ToListAsync(ct), false, ct);
        if (statements.Count == 0) throw new DomainException("There is no locked payroll for this entity in that tax year.", "no_payroll");
        var first = statements[0];
        var headers = new List<string> { "Employee #", "Name" };
        headers.AddRange(first.Identifiers.Select(i => i.Label));
        headers.Add("Pay periods");
        headers.AddRange(first.Boxes.Select(b => b.Label));
        var rows = statements.Select(s =>
        {
            var row = new List<object?> { s.EmployeeNumber, s.EmployeeName };
            row.AddRange(s.Identifiers.Select(i => (object?)i.Text));
            row.Add(s.Periods);
            row.AddRange(s.Boxes.Select(b => b.Amount is { } a ? (object?)a : b.Text));
            return (IReadOnlyList<object?>)row;
        }).ToList();
        return new FileDto(sheets.Export(first.Kind.ToUpperInvariant(), headers, rows, $"{first.Title} – {first.EmployerName} – {first.TaxYearLabel}"),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{first.Kind}-summary-{first.TaxYearLabel}.xlsx");
    }
}

[RequirePermission(Permissions.Payroll.View), RequireModule(Modules.Payroll)]
public sealed record GetYearEndStatementPdfQuery(Guid EmployeeId, int TaxYear, Guid? LegalEntityId) : IQuery<FileDto>;

internal sealed class GetYearEndStatementPdfHandler(IReadStore db, YearEndBuilder builder, IAccessService access, ITenantContext tenant, IPdfGenerator pdf)
    : IRequestHandler<GetYearEndStatementPdfQuery, FileDto>
{
    public async Task<FileDto> Handle(GetYearEndStatementPdfQuery q, CancellationToken ct)
    {
        await access.EnsureCanAccessEmployeeAsync(q.EmployeeId, Permissions.Payroll.View, ct);
        var entity = q.LegalEntityId ?? await YearEndFiles.EntityOfAsync(db, q.EmployeeId, q.TaxYear, ct) ?? throw new NotFoundException("Payslip", q.EmployeeId);
        var statement = (await builder.BuildAsync(entity, q.TaxYear, [q.EmployeeId], false, ct)).FirstOrDefault()
                        ?? throw new DomainException("There is no locked payroll for this employee in that tax year.", "no_payroll");
        return await YearEndFiles.PdfAsync(statement, db, tenant, pdf, ct);
    }
}

[RequirePermission(Permissions.Ess.PayslipView), RequireModule(Modules.Payroll)]
public sealed record GetMyYearEndStatementsQuery : IQuery<IReadOnlyList<MyYearEndDto>>;

internal sealed class GetMyYearEndStatementsHandler(IReadStore db, ICurrentUser user, IPayrollCountryRuleRegistry rules, IClock clock)
    : IRequestHandler<GetMyYearEndStatementsQuery, IReadOnlyList<MyYearEndDto>>
{
    public async Task<IReadOnlyList<MyYearEndDto>> Handle(GetMyYearEndStatementsQuery q, CancellationToken ct)
    {
        if (user.EmployeeId is not { } me) return [];
        var periods = await (from p in db.Query<Payslip>()
                             join r in db.Query<PayrollRun>() on p.PayrollRunId equals r.Id
                             join l in db.Query<LegalEntity>() on r.LegalEntityId equals l.Id
                             where p.EmployeeId == me && !p.IsOnHold && r.RunStatus == PayrollRunStatus.Published
                             select new { r.PeriodStart, l.CountryCode }).ToListAsync(ct);
        var today = DateOnly.FromDateTime(clock.UtcNow);
        return periods.GroupBy(p => (p.CountryCode, Year: TaxYears.Of(TaxYears.StartMonth(rules, p.CountryCode), p.PeriodStart)))
            .Select(g =>
            {
                var start = TaxYears.StartMonth(rules, g.Key.CountryCode);
                var (kind, title) = YearEndBuilder.KindFor(g.Key.CountryCode);
                return new MyYearEndDto(g.Key.Year, TaxYears.Label(start, g.Key.Year), kind, title, g.Count(), new DateOnly(g.Key.Year, start, 1).AddMonths(12) <= today);
            })
            .OrderByDescending(x => x.TaxYear).ToList();
    }
}

[RequirePermission(Permissions.Ess.PayslipView), RequireModule(Modules.Payroll)]
public sealed record GetMyYearEndStatementPdfQuery(int TaxYear) : IQuery<FileDto>;

internal sealed class GetMyYearEndStatementPdfHandler(IReadStore db, ICurrentUser user, YearEndBuilder builder, ITenantContext tenant, IPdfGenerator pdf)
    : IRequestHandler<GetMyYearEndStatementPdfQuery, FileDto>
{
    public async Task<FileDto> Handle(GetMyYearEndStatementPdfQuery q, CancellationToken ct)
    {
        if (user.EmployeeId is not { } me) throw new ForbiddenException("Only employees have year-end statements.");
        var entity = await YearEndFiles.EntityOfAsync(db, me, q.TaxYear, ct) ?? throw new NotFoundException("Payslip", me);
        var statement = (await builder.BuildAsync(entity, q.TaxYear, [me], true, ct)).FirstOrDefault()
                        ?? throw new DomainException("No published payslips in that tax year.", "no_payroll");
        return await YearEndFiles.PdfAsync(statement, db, tenant, pdf, ct);
    }
}
