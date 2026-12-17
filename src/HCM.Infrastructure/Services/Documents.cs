using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Common;
using HCM.Domain.Reporting;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HCM.Infrastructure.Services;

/// <summary>QuestPDF renderer for letters, payslips and tabular reports (LTR and RTL).</summary>
public sealed class PdfGenerator : IPdfGenerator
{
    static PdfGenerator()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // The container image installs Noto (Latin and Arabic) as system fonts; QuestPDF only reads system fonts when asked.
        QuestPDF.Settings.UseSystemFonts = true;
        // Where none of the preferred families exist (a developer machine), render with the bundled font rather than fail.
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
    }

    public byte[] RenderDocument(PdfDocumentModel model) => Document.Create(doc => doc.Page(page =>
    {
        Setup(page, model.Rtl, PageSizes.A4);
        page.Header().Element(h => Header(h, model.LogoUrl, model.Title, model.Subtitle, model.PrimaryColor));
        page.Content().PaddingVertical(12).Column(col =>
        {
            col.Spacing(6);
            foreach (var block in HtmlLite.Parse(model.HtmlLikeBody)) RenderBlock(col, block, model.PrimaryColor);
        });
        page.Footer().Element(f => Footer(f, model.Footer));
    })).GeneratePdf();

    public byte[] RenderPayslip(PayslipPdfModel m) => Document.Create(doc => doc.Page(page =>
    {
        Setup(page, m.Rtl, PageSizes.A4);
        var l = Labels.For(m.Rtl);
        page.Header().Element(h => Header(h, m.LogoUrl, m.CompanyName, m.CompanyAddress, m.PrimaryColor));
        page.Content().PaddingVertical(10).Column(col =>
        {
            col.Spacing(10);
            col.Item().Background(m.PrimaryColor).Padding(6).AlignCenter().Text($"{l.Payslip} — {m.Period}").FontColor(Colors.White).Bold().FontSize(13);
            col.Item().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8).Table(t =>
            {
                t.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(2); c.RelativeColumn(); c.RelativeColumn(2); });
                void Pair(string k, string? v) { t.Cell().Text(k).SemiBold().FontColor(Colors.Grey.Darken2); t.Cell().Text(v ?? "—"); }
                Pair(l.Employee, m.EmployeeName); Pair(l.EmployeeNo, m.EmployeeNumber);
                Pair(l.Department, m.Department); Pair(l.JobTitle, m.JobTitle);
                Pair(l.Bank, m.BankAccount); Pair(l.WorkingDays, Num(m.WorkingDays));
                Pair(l.PaidDays, Num(m.PaidDays)); Pair(l.Lop, Num(m.LopDays));
            });
            col.Item().Row(row =>
            {
                row.Spacing(10);
                row.RelativeItem().Element(e => Lines(e, l.Earnings, m.Earnings, l.Gross, m.Gross, m.Currency, m.PrimaryColor));
                row.RelativeItem().Element(e => Lines(e, l.Deductions, m.Deductions, l.TotalDeductions, m.TotalDeductions, m.Currency, m.PrimaryColor));
            });
            if (m.EmployerContributions.Count > 0)
                col.Item().Element(e => Lines(e, l.Employer, m.EmployerContributions, null, 0, m.Currency, m.PrimaryColor));
            col.Item().Background(Colors.Grey.Lighten4).Border(0.5f).BorderColor(m.PrimaryColor).Padding(10).Row(r =>
            {
                r.RelativeItem().Text(l.Net).Bold().FontSize(13);
                r.AutoItem().Text($"{m.Currency} {Money(m.Net)}").Bold().FontSize(13).FontColor(m.PrimaryColor);
            });
            col.Item().PaddingTop(6).Text(l.SystemGenerated).FontSize(8).FontColor(Colors.Grey.Medium).Italic();
        });
        page.Footer().Element(f => Footer(f, null));
    })).GeneratePdf();

    public byte[] RenderTable(string title, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows, string? subtitle, string primaryColor, string? companyName, bool rtl) =>
        Document.Create(doc => doc.Page(page =>
        {
            Setup(page, rtl, headers.Count > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.DefaultTextStyle(s => s.FontSize(8));
            page.Header().Element(h => Header(h, null, title, string.Join(" · ", new[] { companyName, subtitle }.Where(s => !string.IsNullOrEmpty(s))), primaryColor));
            page.Content().PaddingVertical(8).Table(t =>
            {
                t.ColumnsDefinition(c => { foreach (var _ in headers) c.RelativeColumn(); });
                t.Header(h =>
                {
                    foreach (var header in headers) h.Cell().Background(primaryColor).Padding(3).Text(header).FontColor(Colors.White).SemiBold();
                });
                var i = 0;
                foreach (var row in rows)
                {
                    var bg = i++ % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;
                    for (var c = 0; c < headers.Count; c++)
                        t.Cell().Background(bg).BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(c < row.Count ? row[c] : "");
                }
            });
            page.Footer().Element(f => Footer(f, null));
        })).GeneratePdf();

    private static void Setup(PageDescriptor page, bool rtl, PageSize size)
    {
        page.Size(size);
        page.Margin(28);
        page.DefaultTextStyle(s => s.FontSize(10).FontFamily("Noto Sans", "Noto Sans Arabic", "Arial"));
        if (rtl) page.ContentFromRightToLeft();
    }

    private static void Header(IContainer container, string? logo, string title, string? subtitle, string color) =>
        container.BorderBottom(1.5f).BorderColor(color).PaddingBottom(6).Row(row =>
        {
            if (DataUri.TryDecode(logo) is { } image) row.ConstantItem(90).Height(40).Image(image).FitArea();
            row.RelativeItem().PaddingHorizontal(8).Column(c =>
            {
                c.Item().Text(title).FontSize(15).Bold().FontColor(color);
                if (!string.IsNullOrWhiteSpace(subtitle)) c.Item().Text(subtitle).FontSize(9).FontColor(Colors.Grey.Darken1);
            });
        });

    private static void Footer(IContainer container, string? text) =>
        container.BorderTop(0.5f).BorderColor(Colors.Grey.Lighten1).PaddingTop(4).Row(r =>
        {
            r.RelativeItem().Text(text ?? "").FontSize(7).FontColor(Colors.Grey.Darken1);
            r.AutoItem().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7).FontColor(Colors.Grey.Darken1));
                t.CurrentPageNumber(); t.Span(" / "); t.TotalPages();
            });
        });

    private static void Lines(IContainer container, string heading, IReadOnlyList<(string Name, decimal Amount)> lines, string? totalLabel, decimal total, string currency, string color) =>
        container.Border(0.5f).BorderColor(Colors.Grey.Lighten1).Table(t =>
        {
            t.ColumnsDefinition(c => { c.RelativeColumn(3); c.RelativeColumn(2); });
            t.Header(h => { h.Cell().ColumnSpan(2).Background(Colors.Grey.Lighten3).Padding(5).Text(heading).Bold().FontColor(color); });
            foreach (var (name, amount) in lines)
            {
                t.Cell().PaddingHorizontal(5).PaddingVertical(2).Text(name);
                t.Cell().PaddingHorizontal(5).PaddingVertical(2).AlignRight().Text(Money(amount));
            }
            if (totalLabel is not null)
            {
                t.Cell().BorderTop(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(5).Text(totalLabel).SemiBold();
                t.Cell().BorderTop(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(5).AlignRight().Text($"{currency} {Money(total)}").SemiBold();
            }
        });

    private static void RenderBlock(ColumnDescriptor col, HtmlLite.Block block, string color)
    {
        switch (block)
        {
            case HtmlLite.Paragraph p:
                col.Item().PaddingLeft(p.Indent * 14).Text(t =>
                {
                    if (p.Align == "center") t.AlignCenter(); else if (p.Align == "right") t.AlignRight(); else if (p.Align == "justify") t.Justify();
                    if (p.Bullet is not null) t.Span(p.Bullet + " ");
                    foreach (var run in p.Runs)
                    {
                        var span = t.Span(run.Text).FontSize(p.HeadingLevel switch { 1 => 16, 2 => 13, 3 => 11.5f, _ => 10 });
                        if (run.Bold || p.HeadingLevel > 0) span.Bold();
                        if (run.Italic) span.Italic();
                        if (run.Underline) span.Underline();
                        if (p.HeadingLevel > 0) span.FontColor(color);
                    }
                });
                break;
            case HtmlLite.Rule:
                col.Item().PaddingVertical(4).LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
                break;
            case HtmlLite.TableBlock tb when tb.Rows.Count > 0:
                var columns = tb.Rows.Max(r => r.Count);
                col.Item().Table(t =>
                {
                    t.ColumnsDefinition(c => { for (var i = 0; i < columns; i++) c.RelativeColumn(); });
                    foreach (var row in tb.Rows)
                        for (var i = 0; i < columns; i++)
                        {
                            var cell = i < row.Count ? row[i] : new HtmlLite.Cell("", false);
                            var text = t.Cell().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Background(cell.Header ? Colors.Grey.Lighten3 : Colors.White).Padding(4).Text(cell.Text);
                            if (cell.Header) text.SemiBold();
                        }
                });
                break;
        }
    }

    private static string Money(decimal v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);
    private static string Num(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private sealed record Labels(string Payslip, string Employee, string EmployeeNo, string Department, string JobTitle, string Bank, string WorkingDays, string PaidDays,
        string Lop, string Earnings, string Deductions, string Employer, string Gross, string TotalDeductions, string Net, string SystemGenerated)
    {
        private static readonly Labels En = new("Payslip", "Employee", "Employee No.", "Department", "Job title", "Bank account", "Working days", "Paid days", "Loss of pay days",
            "Earnings", "Deductions", "Employer contributions", "Gross earnings", "Total deductions", "Net pay", "This is a system-generated payslip and does not require a signature.");
        private static readonly Labels Ar = new("قسيمة الراتب", "الموظف", "الرقم الوظيفي", "القسم", "المسمى الوظيفي", "الحساب البنكي", "أيام العمل", "الأيام المدفوعة", "أيام بدون أجر",
            "المستحقات", "الاستقطاعات", "مساهمات صاحب العمل", "إجمالي المستحقات", "إجمالي الاستقطاعات", "صافي الراتب", "هذه القسيمة صادرة إلكترونيًا ولا تتطلب توقيعًا.");
        public static Labels For(bool rtl) => rtl ? Ar : En;
    }
}

internal static class DataUri
{
    /// <summary>Only inline data: URIs are embedded; remote images are never fetched while rendering (avoids SSRF).</summary>
    public static byte[]? TryDecode(string? uri)
    {
        if (string.IsNullOrEmpty(uri) || !uri.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return null;
        var comma = uri.IndexOf(',');
        if (comma < 0 || !uri[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
        try { return Convert.FromBase64String(uri[(comma + 1)..]); } catch (FormatException) { return null; }
    }
}

/// <summary>Tiny, forgiving HTML subset parser for letter templates: h1-h3, p, div, br, b/strong, i/em, u, ul/ol/li, table/tr/td/th, hr.</summary>
internal static partial class HtmlLite
{
    internal abstract record Block;
    internal sealed record Run(string Text, bool Bold, bool Italic, bool Underline);
    internal sealed record Paragraph(List<Run> Runs, int HeadingLevel, string? Bullet, int Indent, string? Align) : Block;
    internal sealed record Rule : Block;
    internal sealed record Cell(string Text, bool Header);
    internal sealed record TableBlock(List<List<Cell>> Rows) : Block;

    [GeneratedRegex(@"<(/?)([a-zA-Z0-9]+)([^>]*)>|([^<]+)", RegexOptions.Singleline)]
    private static partial Regex Token();
    [GeneratedRegex(@"text-align\s*:\s*(left|right|center|justify)", RegexOptions.IgnoreCase)]
    private static partial Regex AlignStyle();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    [GeneratedRegex(@"<(script|style)[^>]*>.*?</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptOrStyle();

    public static List<Block> Parse(string html)
    {
        var blocks = new List<Block>();
        var runs = new List<Run>();
        int bold = 0, italic = 0, underline = 0, heading = 0;
        string? align = null;
        var lists = new Stack<(bool Ordered, int Counter)>();
        string? bullet = null;
        TableBlock? table = null;
        List<Cell>? row = null;
        StringBuilder? cell = null;
        var cellHeader = false;

        void Flush()
        {
            var trimmed = Trim(runs);
            if (trimmed.Count > 0) blocks.Add(new Paragraph(trimmed, heading, bullet, Math.Max(0, lists.Count - (bullet is null ? 0 : 1)), align));
            runs = [];
            bullet = null;
        }

        foreach (Match m in Token().Matches(ScriptOrStyle().Replace(html ?? "", "")))
        {
            if (m.Groups[4].Success)
            {
                var text = Spaces().Replace(WebUtility.HtmlDecode(m.Groups[4].Value), " ");
                if (cell is not null) cell.Append(text);
                else if (text.Length > 0) runs.Add(new Run(text, bold > 0, italic > 0, underline > 0));
                continue;
            }
            var closing = m.Groups[1].Value == "/";
            var tag = m.Groups[2].Value.ToLowerInvariant();
            var attrs = m.Groups[3].Value;
            switch (tag)
            {
                case "b" or "strong": bold += closing ? -1 : 1; bold = Math.Max(0, bold); break;
                case "i" or "em": italic += closing ? -1 : 1; italic = Math.Max(0, italic); break;
                case "u": underline += closing ? -1 : 1; underline = Math.Max(0, underline); break;
                case "br":
                    if (cell is not null) cell.Append(' ');
                    else { Flush(); }
                    break;
                case "hr": Flush(); blocks.Add(new Rule()); break;
                case "h1" or "h2" or "h3" or "h4":
                    Flush();
                    heading = closing ? 0 : Math.Min(3, tag[1] - '0');
                    if (!closing) align = AlignOf(attrs);
                    break;
                case "p" or "div":
                    Flush();
                    align = closing ? null : AlignOf(attrs);
                    break;
                case "ul" or "ol":
                    Flush();
                    if (closing) { if (lists.Count > 0) lists.Pop(); }
                    else lists.Push((tag == "ol", 0));
                    break;
                case "li":
                    Flush();
                    if (!closing && lists.Count > 0)
                    {
                        var (ordered, counter) = lists.Pop();
                        counter++;
                        lists.Push((ordered, counter));
                        bullet = ordered ? $"{counter}." : "•";
                    }
                    break;
                case "table":
                    Flush();
                    if (closing) { if (table is not null) blocks.Add(table); table = null; }
                    else table = new TableBlock([]);
                    break;
                case "tr":
                    if (table is null) break;
                    if (closing) { if (row is { Count: > 0 }) table.Rows.Add(row); row = null; }
                    else row = [];
                    break;
                case "td" or "th":
                    if (row is null) break;
                    if (closing) { if (cell is not null) row.Add(new Cell(cell.ToString().Trim(), cellHeader)); cell = null; }
                    else { cell = new StringBuilder(); cellHeader = tag == "th"; }
                    break;
            }
        }
        Flush();
        if (table is not null) blocks.Add(table);
        return blocks;
    }

    private static string? AlignOf(string attrs)
    {
        var m = AlignStyle().Match(attrs);
        if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
        return attrs.Contains("align=\"center\"", StringComparison.OrdinalIgnoreCase) ? "center" : attrs.Contains("align=\"right\"", StringComparison.OrdinalIgnoreCase) ? "right" : null;
    }

    private static List<Run> Trim(List<Run> runs)
    {
        var list = runs.Where(r => r.Text.Length > 0).ToList();
        if (list.Count == 0) return list;
        list[0] = list[0] with { Text = list[0].Text.TrimStart() };
        list[^1] = list[^1] with { Text = list[^1].Text.TrimEnd() };
        return list.All(r => r.Text.Length == 0) ? [] : list;
    }
}

/// <summary>ClosedXML/CSV import-export.</summary>
public sealed class SpreadsheetService : ISpreadsheetService
{
    private const int MaxImportRows = 50_000;

    public byte[] Export(string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows, string? title = null)
    {
        using var wb = new XLWorkbook();
        var name = new string(sheetName.Where(c => !"[]:*?/\\".Contains(c)).ToArray());
        var ws = wb.Worksheets.Add(string.IsNullOrWhiteSpace(name) ? "Sheet1" : name.Length > 31 ? name[..31] : name);
        var r = 1;
        if (!string.IsNullOrWhiteSpace(title))
        {
            ws.Cell(r, 1).Value = title;
            ws.Cell(r, 1).Style.Font.Bold = true;
            ws.Cell(r, 1).Style.Font.FontSize = 14;
            r += 2;
        }
        var headerRow = r;
        for (var c = 0; c < headers.Count; c++)
        {
            var cell = ws.Cell(r, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }
        foreach (var row in rows)
        {
            r++;
            for (var c = 0; c < row.Count && c < headers.Count; c++) SetValue(ws.Cell(r, c + 1), row[c]);
        }
        if (r > headerRow) ws.Range(headerRow, 1, r, Math.Max(1, headers.Count)).SetAutoFilter();
        ws.SheetView.FreezeRows(headerRow);
        ws.Columns(1, Math.Max(1, headers.Count)).AdjustToContents(headerRow, Math.Min(r, headerRow + 500), 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public byte[] ExportCsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendJoin(',', headers.Select(Csv)).Append("\r\n");
        foreach (var row in rows) sb.AppendJoin(',', row.Select(v => Csv(Format(v)))).Append("\r\n");
        // BOM so Excel opens UTF-8 (Arabic) correctly.
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public IReadOnlyList<IReadOnlyDictionary<string, string?>> Read(Stream content, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" or ".xlsm" => ReadExcel(content),
            ".csv" or ".txt" => ReadCsv(content),
            _ => throw new DomainException("Only .xlsx and .csv files can be imported.", "unsupported_file")
        };
    }

    private static List<IReadOnlyDictionary<string, string?>> ReadExcel(Stream content)
    {
        using var wb = new XLWorkbook(content);
        var ws = wb.Worksheets.First();
        var used = ws.RangeUsed();
        if (used is null) return [];
        var firstRow = used.FirstRow().RowNumber();
        var lastRow = used.LastRow().RowNumber();
        var lastCol = used.LastColumn().ColumnNumber();
        var headers = Enumerable.Range(1, lastCol).Select(c => ws.Cell(firstRow, c).GetFormattedString().Trim()).ToList();
        if (lastRow - firstRow > MaxImportRows) throw new DomainException($"The file has more than {MaxImportRows:N0} rows.", "import_too_large");
        var result = new List<IReadOnlyDictionary<string, string?>>();
        for (var r = firstRow + 1; r <= lastRow; r++)
        {
            var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var any = false;
            for (var c = 1; c <= lastCol; c++)
            {
                if (string.IsNullOrEmpty(headers[c - 1])) continue;
                var cell = ws.Cell(r, c);
                string? value = cell.IsEmpty() ? null : cell.DataType switch
                {
                    XLDataType.DateTime => cell.GetDateTime().ToString(cell.GetDateTime().TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                    XLDataType.Number => cell.GetDouble().ToString(CultureInfo.InvariantCulture),
                    XLDataType.Boolean => cell.GetBoolean() ? "true" : "false",
                    _ => cell.GetFormattedString().Trim()
                };
                if (!string.IsNullOrEmpty(value)) any = true;
                dict[headers[c - 1]] = string.IsNullOrEmpty(value) ? null : value;
            }
            if (any) result.Add(dict);
        }
        return result;
    }

    private static List<IReadOnlyDictionary<string, string?>> ReadCsv(Stream content)
    {
        using var reader = new StreamReader(content, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var records = ParseCsv(reader).ToList();
        if (records.Count == 0) return [];
        if (records.Count - 1 > MaxImportRows) throw new DomainException($"The file has more than {MaxImportRows:N0} rows.", "import_too_large");
        var headers = records[0].Select(h => h.Trim()).ToList();
        var result = new List<IReadOnlyDictionary<string, string?>>();
        foreach (var rec in records.Skip(1))
        {
            if (rec.All(string.IsNullOrWhiteSpace)) continue;
            var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < headers.Count; i++)
                if (headers[i].Length > 0) dict[headers[i]] = i < rec.Count && !string.IsNullOrWhiteSpace(rec[i]) ? rec[i].Trim() : null;
            result.Add(dict);
        }
        return result;
    }

    private static IEnumerable<List<string>> ParseCsv(TextReader reader)
    {
        var record = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        int ch;
        while ((ch = reader.Read()) != -1)
        {
            var c = (char)ch;
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (reader.Peek() == '"') { field.Append('"'); reader.Read(); }
                    else inQuotes = false;
                }
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"': inQuotes = true; break;
                case ',': record.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n': record.Add(field.ToString()); field.Clear(); yield return record; record = []; break;
                default: field.Append(c); break;
            }
        }
        if (field.Length > 0 || record.Count > 0) { record.Add(field.ToString()); yield return record; }
    }

    private static void SetValue(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null: break;
            case DateTime dt: cell.Value = dt; cell.Style.DateFormat.Format = dt.TimeOfDay == TimeSpan.Zero ? "yyyy-mm-dd" : "yyyy-mm-dd hh:mm"; break;
            case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "yyyy-mm-dd"; break;
            case decimal m: cell.Value = m; cell.Style.NumberFormat.Format = "#,##0.00"; break;
            case double or float: cell.Value = Convert.ToDouble(value, CultureInfo.InvariantCulture); break;
            case int or long or short: cell.Value = Convert.ToInt64(value, CultureInfo.InvariantCulture); break;
            case bool b: cell.Value = b; break;
            default:
                var s = value.ToString() ?? "";
                // Neutralise spreadsheet formula injection.
                cell.Value = s.Length > 0 && "=+-@".Contains(s[0]) ? "'" + s : s;
                break;
        }
    }

    internal static string Format(object? v) => v switch
    {
        null => "",
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? ""
    };

    private static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0]) && !decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out _)) value = "'" + value;
        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}

/// <summary>Turns a report result into Excel, CSV or PDF.</summary>
public sealed class ExportService(ISpreadsheetService spreadsheets, IPdfGenerator pdf, ITenantContext tenant, IReadStore db) : IExportService
{
    public async Task<(byte[] Content, string ContentType, string FileName)> ExportAsync(string title, ReportResult result, ExportFormat format, CancellationToken ct)
    {
        var headers = result.Columns.Select(c => c.Label).ToList();
        var rows = result.Rows.Select(r => (IReadOnlyList<object?>)result.Columns.Select(c => r.TryGetValue(c.Key, out var v) ? v : null).ToList()).ToList();
        if (result.Totals is { Count: > 0 } totals)
            rows.Add(result.Columns.Select((c, i) => i == 0 && !totals.ContainsKey(c.Key) ? (object?)"Total" : totals.TryGetValue(c.Key, out var v) ? v : null).ToList());
        var safe = new string(title.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray()).Trim('_');
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmm");
        var fileBase = $"{(safe.Length == 0 ? "report" : safe)}-{stamp}";
        switch (format)
        {
            case ExportFormat.Csv:
                return (spreadsheets.ExportCsv(headers, rows), "text/csv", fileBase + ".csv");
            case ExportFormat.Pdf:
                var (company, color) = await BrandingAsync(ct);
                var text = rows.Select(r => (IReadOnlyList<string>)r.Select(SpreadsheetService.Format).ToList()).ToList();
                var subtitle = $"{result.TotalRows:N0} rows{(result.HasMore ? " (truncated)" : "")} · {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC";
                var rtl = System.Globalization.CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;
                return (pdf.RenderTable(title, headers, text, subtitle, color, company, rtl), "application/pdf", fileBase + ".pdf");
            default:
                return (spreadsheets.Export(title, headers, rows, title), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileBase + ".xlsx");
        }
    }

    private async Task<(string? Company, string Color)> BrandingAsync(CancellationToken ct)
    {
        if (tenant.TenantId is not { } tid) return (null, "#1E3A8A");
        var t = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.Query<HCM.Domain.Tenancy.Tenant>().Where(x => x.Id == tid), ct);
        return (t?.Name, t?.Branding.PrimaryColor ?? "#1E3A8A");
    }
}
