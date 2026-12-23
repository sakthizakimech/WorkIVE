using HCM.Domain.Configuration;
using HCM.Domain.Reporting;
using HCM.Domain.Workflow;

namespace HCM.Application.Common.Abstractions;

public interface IFileStorage
{
    Task<string> SaveAsync(Guid tenantId, string category, string fileName, Stream content, CancellationToken ct);
    Task<Stream> OpenAsync(string storageKey, CancellationToken ct);
    Task DeleteAsync(string storageKey, CancellationToken ct);
}

public sealed record EmailMessage(IReadOnlyList<string> To, string Subject, string HtmlBody, IReadOnlyList<EmailAttachment>? Attachments = null);
public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

public interface IEmailSender { Task SendAsync(EmailMessage message, CancellationToken ct); }
public interface ISmsSender { Task SendAsync(string phone, string text, CancellationToken ct); }
public interface IWhatsAppSender { Task SendAsync(string phone, string text, CancellationToken ct); }
public interface IPushSender { Task SendAsync(Guid tenantId, Guid userId, string title, string body, string? link, CancellationToken ct); }

/// <summary>Real-time push to connected clients (SignalR).</summary>
public interface IRealtimeNotifier
{
    Task ToUserAsync(Guid userId, string method, object payload, CancellationToken ct = default);
    Task ToTenantAsync(Guid tenantId, string method, object payload, CancellationToken ct = default);
}

public sealed record NotificationRequest(
    Guid TenantId, IReadOnlyCollection<Guid> UserIds, string EventCode, IReadOnlyDictionary<string, string> Data, string? Link = null,
    IReadOnlyCollection<NotificationChannel>? Channels = null);

/// <summary>Renders templates per event/channel/language and delivers them.</summary>
public interface INotificationService
{
    Task NotifyAsync(NotificationRequest request, CancellationToken ct);
}

public interface ITemplateRenderer
{
    string Render(string template, IReadOnlyDictionary<string, string> data);
}

public sealed record PdfDocumentModel(string Title, string? Subtitle, string HtmlLikeBody, string? LogoUrl, string PrimaryColor, string? Footer, bool Rtl);

public interface IPdfGenerator
{
    byte[] RenderDocument(PdfDocumentModel model);
    byte[] RenderPayslip(PayslipPdfModel model);
    byte[] RenderTable(string title, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows, string? subtitle, string primaryColor, string? companyName, bool rtl);
}

public sealed record PayslipPdfModel(
    string CompanyName, string? CompanyAddress, string? LogoUrl, string PrimaryColor, string Period, string EmployeeName, string EmployeeNumber,
    string? Department, string? JobTitle, string? BankAccount, string Currency, decimal WorkingDays, decimal PaidDays, decimal LopDays,
    IReadOnlyList<(string Name, decimal Amount)> Earnings, IReadOnlyList<(string Name, decimal Amount)> Deductions,
    IReadOnlyList<(string Name, decimal Amount)> EmployerContributions, decimal Gross, decimal TotalDeductions, decimal Net, bool Rtl);

public interface ISpreadsheetService
{
    byte[] Export(string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows, string? title = null);
    byte[] ExportCsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<object?>> rows);
    IReadOnlyList<IReadOnlyDictionary<string, string?>> Read(Stream content, string fileName);
}

public sealed record PaymentCheckoutResult(string SessionId, string? Url);
public sealed record PaymentChargeResult(bool Succeeded, string? PaymentId, string? Error);

public sealed record RazorpayOrder(string Id, long Amount, string Currency);

/// <summary>Razorpay Standard Checkout: orders are created and payments verified on the server; only the key id reaches the browser.</summary>
public interface IRazorpayCheckout
{
    string? KeyId { get; }
    /// <summary>Configured, and used for invoices in this currency.</summary>
    bool Supports(string currency);
    Task<RazorpayOrder> CreateOrderAsync(decimal amount, string currency, string receipt, CancellationToken ct);
    /// <summary>Returns part or all of a payment made through Razorpay.</summary>
    Task<PaymentChargeResult> RefundAsync(string paymentId, decimal amount, string currency, string idempotencyKey, CancellationToken ct);
    /// <summary>True when the signature is HMAC-SHA256(order_id|payment_id) with the key secret.</summary>
    bool IsAuthentic(string orderId, string paymentId, string signature);
}

/// <summary>Payment provider abstraction (Stripe implementation in Infrastructure).</summary>
public interface IPaymentGateway
{
    Task<string> EnsureCustomerAsync(Guid tenantId, string name, string? email, string? existingCustomerId, CancellationToken ct);
    Task<PaymentChargeResult> ChargeAsync(string customerId, decimal amount, string currency, string description, string idempotencyKey, CancellationToken ct);
    /// <param name="reference">Opaque reference echoed back on the webhook (our invoice id).</param>
    Task<PaymentCheckoutResult> CreateCheckoutAsync(string customerId, decimal amount, string currency, string description, string reference, string successUrl, string cancelUrl, CancellationToken ct);
    Task<PaymentChargeResult> RefundAsync(string paymentId, decimal amount, string currency, string idempotencyKey, CancellationToken ct);
}

public interface IBackgroundJobs
{
    string Enqueue<T>(System.Linq.Expressions.Expression<Func<T, Task>> job);
    string Schedule<T>(System.Linq.Expressions.Expression<Func<T, Task>> job, TimeSpan delay);
    void Recurring<T>(string id, System.Linq.Expressions.Expression<Func<T, Task>> job, string cron, string? timeZone = null);
    void RemoveRecurring(string id);
}

public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);
    Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default);
    Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan ttl, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);
    /// <summary>Invalidates every key that starts with the prefix (tenant-scoped caches).</summary>
    Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default);
}

public interface IFieldEncryptor
{
    string Encrypt(string plain);
    string Decrypt(string cipher);
}

public interface INumberSequenceService
{
    Task<string> NextAsync(string code, CancellationToken ct, string? legalEntityCode = null);
}

/// <summary>Loads (tracked) workflow subjects by type so the engine can apply transitions.</summary>
public interface IWorkflowSubjectStore
{
    Task<IWorkflowSubject> LoadAsync(string subjectType, Guid subjectId, CancellationToken ct);
}

public interface IExportService
{
    Task<(byte[] Content, string ContentType, string FileName)> ExportAsync(string title, ReportResult result, ExportFormat format, CancellationToken ct);
}

public sealed record ReportColumnMeta(string Key, string Label, string DataType, string? Format, bool Masked);
public sealed record ReportResult(IReadOnlyList<ReportColumnMeta> Columns, IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows, int TotalRows, bool HasMore,
    IReadOnlyDictionary<string, object?>? Totals = null);

/// <summary>Bulk deletes for retention policies (set-based, bypasses change tracking).</summary>
public interface IDataRetentionStore
{
    Task<int> PurgeAuditLogsAsync(Guid tenantId, DateTime before, CancellationToken ct);
    Task<int> PurgeLoginHistoryAsync(Guid tenantId, DateTime before, CancellationToken ct);
    Task<int> PurgeNotificationsAsync(Guid tenantId, DateTime before, CancellationToken ct);
    /// <summary>Removes personal values from audit snapshots of an anonymised employee.</summary>
    Task<int> ScrubAuditForEntityAsync(Guid tenantId, string entityType, string entityId, CancellationToken ct);
}

/// <summary>Normalised payment-provider webhook (signature verified by the Infrastructure adapter).</summary>
public sealed record PaymentWebhookEvent(string EventId, PaymentWebhookType Type, string? CustomerId, string? PaymentId, string? Reference, decimal Amount, string Currency, string? FailureReason);
public enum PaymentWebhookType { CheckoutCompleted = 0, PaymentSucceeded = 1, PaymentFailed = 2, Refunded = 3 }

/// <summary>Seeds a new tenant's defaults (security groups, menus, leave types, sequences, templates, country rules, dashboards).</summary>
public interface ITenantProvisioner
{
    Task ProvisionAsync(Guid tenantId, string countryCode, string baseCurrency, CancellationToken ct);

    /// <summary>Adds a country's statutory leave types, public holidays and pay components; skips anything already present.</summary>
    Task AddCountryAsync(Guid tenantId, string countryCode, CancellationToken ct);

    /// <summary>Applies one-time upgrades the tenant has not had yet, such as permissions added to system groups after it was created.</summary>
    Task UpgradeAsync(Guid tenantId, CancellationToken ct);
}
