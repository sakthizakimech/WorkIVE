using System.Net;
using HCM.Application.Common.Abstractions;
using HCM.Application.Common.Security;
using HCM.Application.Common.Settings;
using HCM.Domain.Common;
using HCM.Domain.Configuration;
using HCM.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace HCM.Infrastructure.Messaging;

/// <summary>
/// Resolves the template for each recipient's language and each enabled channel, stores the in-app notification (and a delivery log
/// row per external channel), pushes it to connected clients and sends e-mail/SMS/WhatsApp/web-push. A failing channel never blocks the others.
/// Template lookup order: tenant template in the user's language → global template in the user's language → tenant/global English → built-in default.
/// </summary>
public sealed class NotificationService(
    IReadStore db, IRepository<Notification> notifications, IUnitOfWork uow, ITenantContext tenantContext, IUserDirectory directory,
    ISettingsProvider<NotificationSettings> settings, ITemplateRenderer renderer, IRealtimeNotifier realtime, IEmailSender email, ISmsSender sms,
    IWhatsAppSender whatsApp, IPushSender push, IConfiguration configuration, ILogger<NotificationService> logger) : INotificationService
{
    public async Task NotifyAsync(NotificationRequest request, CancellationToken ct)
    {
        if (request.UserIds.Count == 0) return;
        using var scope = tenantContext.BeginScope(request.TenantId);
        var config = await settings.GetAsync(null, ct);
        var channels = (request.Channels ?? DefaultChannels).Where(c => Enabled(config, c)).ToHashSet();
        if (channels.Count == 0) return;
        var recipients = (await directory.GetManyAsync(request.UserIds.Distinct(), ct)).Where(u => u.IsActive && u.TenantId == request.TenantId).ToList();
        if (recipients.Count == 0) return;

        var templates = await db.Query<NotificationTemplate>().Where(t => t.EventCode == request.EventCode && t.IsActive).ToListAsync(ct);
        var baseUrl = (configuration["App:PublicUrl"] ?? "").TrimEnd('/');
        var absoluteLink = request.Link is null ? null : request.Link.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? request.Link : baseUrl + request.Link;
        var deliveries = new List<(Notification Log, UserDirectoryEntry User, string Subject, string Body)>();

        foreach (var user in recipients)
        {
            var language = Language(user.Culture);
            var data = new Dictionary<string, string>(request.Data, StringComparer.OrdinalIgnoreCase)
            {
                ["user.name"] = user.DisplayName,
                ["link"] = absoluteLink ?? baseUrl
            };
            foreach (var channel in channels)
            {
                var (subjectTpl, bodyTpl) = Pick(templates, channel, language, request.EventCode);
                // E-mail bodies are HTML: encode the merge values; the other channels are plain text.
                var values = channel == NotificationChannel.Email ? data.ToDictionary(kv => kv.Key, kv => WebUtility.HtmlEncode(kv.Value)) : data;
                var subject = renderer.Render(subjectTpl ?? "", data);
                var body = renderer.Render(bodyTpl, values);
                if (channel == NotificationChannel.Email && !string.IsNullOrEmpty(absoluteLink) && !bodyTpl.Contains("{{link}}", StringComparison.Ordinal))
                    body += $"<p><a href=\"{WebUtility.HtmlEncode(absoluteLink)}\">{(language == "ar" ? "فتح في النظام" : "Open in WorkIVE")}</a></p>";
                if (channel is NotificationChannel.Sms or NotificationChannel.WhatsApp && string.IsNullOrEmpty(user.PhoneNumber)) continue;
                if (channel == NotificationChannel.Email && string.IsNullOrEmpty(user.Email)) continue;
                var title = string.IsNullOrWhiteSpace(subject) ? Humanize(request.EventCode) : subject;
                var log = Notification.Create(request.TenantId, user.UserId, request.EventCode, channel, title, body, request.Link);
                await notifications.AddAsync(log, ct);
                deliveries.Add((log, user, title, body));
            }
        }
        await uow.SaveChangesAsync(ct);

        foreach (var (log, user, subject, body) in deliveries)
        {
            try
            {
                switch (log.Channel)
                {
                    case NotificationChannel.InApp:
                        await realtime.ToUserAsync(user.UserId, "notification", new { log.Id, log.EventCode, log.Title, log.Body, log.Link, log.CreatedAt }, ct);
                        continue;
                    case NotificationChannel.Email:
                        await email.SendAsync(new EmailMessage([user.Email], subject, Wrap(body, Language(user.Culture) == "ar")), ct);
                        break;
                    case NotificationChannel.Sms:
                        await sms.SendAsync(user.PhoneNumber!, body, ct);
                        break;
                    case NotificationChannel.WhatsApp:
                        await whatsApp.SendAsync(user.PhoneNumber!, body, ct);
                        break;
                    case NotificationChannel.Push:
                        await push.SendAsync(request.TenantId, user.UserId, subject, body, request.Link, ct);
                        break;
                }
                log.MarkDelivered();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Notification {Event} via {Channel} failed for user {UserId}", request.EventCode, log.Channel, user.UserId);
                log.MarkFailed(ex.Message);
            }
        }
        if (deliveries.Any(d => d.Log.Channel != NotificationChannel.InApp)) await uow.SaveChangesAsync(ct);
    }

    private static readonly NotificationChannel[] DefaultChannels = [NotificationChannel.InApp, NotificationChannel.Email, NotificationChannel.Push];

    private static bool Enabled(NotificationSettings s, NotificationChannel c) => c switch
    {
        NotificationChannel.InApp => s.InApp,
        NotificationChannel.Email => s.Email,
        NotificationChannel.Sms => s.Sms,
        NotificationChannel.Push => s.Push,
        NotificationChannel.WhatsApp => s.WhatsApp,
        _ => false
    };

    private static string Language(string? culture) => string.IsNullOrEmpty(culture) ? "en" : culture.Split('-')[0].ToLowerInvariant();

    private static (string? Subject, string Body) Pick(List<NotificationTemplate> templates, NotificationChannel channel, string language, string eventCode)
    {
        NotificationTemplate? Find(NotificationChannel ch, string lang) =>
            templates.Where(t => t.Channel == ch && t.Language == lang).OrderByDescending(t => t.TenantId is not null).FirstOrDefault();
        var t = Find(channel, language) ?? Find(channel, "en");
        if (t is not null) return (t.Subject, t.Body);
        // Channels without their own template reuse the in-app text.
        var inApp = channel != NotificationChannel.InApp ? Find(NotificationChannel.InApp, language) ?? Find(NotificationChannel.InApp, "en") : null;
        if (inApp is not null) return (inApp.Subject, inApp.Body);
        var d = DefaultNotificationTemplates.Find(eventCode, language);
        return (d.Subject, d.Body);
    }

    private static string Humanize(string code) => string.Join(' ', code.Split('.', '_').Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));

    private static string Wrap(string body, bool rtl) =>
        $"<!DOCTYPE html><html dir=\"{(rtl ? "rtl" : "ltr")}\"><body style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#1f2937;line-height:1.5\">" +
        $"<div style=\"max-width:600px;margin:0 auto;padding:24px\">{body}<hr style=\"border:none;border-top:1px solid #e5e7eb;margin-top:24px\"/>" +
        $"<p style=\"font-size:12px;color:#6b7280\">{(rtl ? "رسالة آلية من نظام WorkIVE للموارد البشرية." : "This is an automated message from WorkIVE HCM.")}</p></div></body></html>";
}

/// <summary>Built-in fallback texts (English and Arabic) for every event the platform raises. Also used to seed editable templates.</summary>
public static class DefaultNotificationTemplates
{
    public sealed record Entry(string EventCode, string SubjectEn, string BodyEn, string SubjectAr, string BodyAr);

    public static readonly IReadOnlyList<Entry> All =
    [
        new("workflow.task.assigned", "Approval required: {{type}}", "You have a new {{type}} awaiting your approval{{#if due}} (due {{due}}){{/if}}.",
            "مطلوب موافقة: {{type}}", "لديك طلب {{type}} جديد بانتظار موافقتك{{#if due}} (الموعد النهائي {{due}}){{/if}}."),
        new("workflow.request.approved", "Your {{type}} was approved", "Good news, {{user.name}}: your {{type}} has been approved.",
            "تمت الموافقة على {{type}}", "مرحبًا {{user.name}}، تمت الموافقة على طلب {{type}} الخاص بك."),
        new("workflow.request.rejected", "Your {{type}} was rejected", "Your {{type}} was rejected.{{#if comment}} Comment: {{comment}}{{/if}}",
            "تم رفض {{type}}", "تم رفض طلب {{type}} الخاص بك.{{#if comment}} الملاحظة: {{comment}}{{/if}}"),
        new("workflow.request.closed", "Your {{type}} was closed", "Your {{type}} has been closed ({{outcome}}).",
            "تم إغلاق {{type}}", "تم إغلاق طلب {{type}} الخاص بك ({{outcome}})."),
        new("workflow.request.returned", "Your {{type}} needs changes", "Your {{type}} was returned for changes.{{#if comment}} Comment: {{comment}}{{/if}}",
            "طلب {{type}} يحتاج إلى تعديل", "تمت إعادة طلب {{type}} لإجراء تعديلات.{{#if comment}} الملاحظة: {{comment}}{{/if}}"),
        new("workflow.comment", "New comment on {{type}}", "{{author}} commented: {{comment}}", "تعليق جديد على {{type}}", "علّق {{author}}: {{comment}}"),
        new("workflow.sla_breached", "Approval overdue: {{type}}", "A {{type}} assigned to you is past its due time. Please act on it.",
            "تأخر في الموافقة: {{type}}", "تجاوز طلب {{type}} المسند إليك الوقت المحدد. يرجى اتخاذ إجراء."),
        new("roster.published", "Your roster was updated", "Your roster for {{from}} to {{to}} has been published.",
            "تم تحديث جدول مناوباتك", "تم نشر جدول مناوباتك من {{from}} إلى {{to}}."),
        new("roster.swap.requested", "Shift swap request", "{{employee}} asks you to take their shift on {{date}}.",
            "طلب تبديل مناوبة", "يطلب منك {{employee}} تغطية مناوبته يوم {{date}}."),
        new("roster.swap.approval", "Shift swap to approve", "Two colleagues agreed to swap a shift on {{date}}.",
            "تبديل مناوبة بانتظار الموافقة", "اتفق زميلان على تبديل مناوبة يوم {{date}}."),
        new("roster.swap.accepted", "Your colleague accepted the swap", "The swap of your shift on {{date}} now waits for approval.",
            "وافق زميلك على التبديل", "تبديل مناوبتك يوم {{date}} بانتظار الموافقة الآن."),
        new("roster.swap.approved", "Shift swap confirmed", "Your shift on {{date}} has been handed over. Your roster is updated.",
            "تم تأكيد تبديل المناوبة", "تم نقل مناوبتك يوم {{date}} وتحديث جدولك."),
        new("roster.swap.refused", "Shift swap refused", "The swap of your shift on {{date}} was refused. The shift stays yours.",
            "تم رفض تبديل المناوبة", "تم رفض تبديل مناوبتك يوم {{date}}. تبقى المناوبة لك."),
        new("announcement.published", "{{title}}", "{{title}}", "{{title}}", "{{title}}"),
        new("employee.document.expiring", "Document expiring: {{document}}", "{{employee}}'s {{document}} expires on {{expiry}} ({{days}} days).",
            "مستند على وشك الانتهاء: {{document}}", "ينتهي {{document}} الخاص بـ {{employee}} بتاريخ {{expiry}} (بعد {{days}} يومًا)."),
        new("employee.change.applied", "Your profile was updated", "The requested change to your profile has been applied.",
            "تم تحديث ملفك", "تم تطبيق التغيير المطلوب على ملفك الشخصي."),
        new("payroll.payslip.published", "Your payslip for {{period}} is ready", "Your payslip for {{period}} is now available in self-service.",
            "قسيمة راتب {{period}} جاهزة", "قسيمة راتبك لشهر {{period}} متاحة الآن في الخدمة الذاتية."),
        new("leave.approved", "Leave approved", "Your {{leaveType}} from {{start}} to {{end}} was approved.", "تمت الموافقة على الإجازة", "تمت الموافقة على {{leaveType}} من {{start}} إلى {{end}}."),
        new("leave.rejected", "Leave rejected", "Your {{leaveType}} request from {{start}} to {{end}} was rejected.", "تم رفض الإجازة", "تم رفض طلب {{leaveType}} من {{start}} إلى {{end}}."),
        new("asset.assigned", "Asset assigned: {{asset}}", "{{asset}} has been assigned to you.", "تم تسليم أصل: {{asset}}", "تم تسليمك {{asset}}."),
        new("asset.returned", "Asset returned: {{asset}}", "The return of {{asset}} has been recorded.", "تم إرجاع أصل: {{asset}}", "تم تسجيل إرجاع {{asset}}."),
        new("asset.request.approved", "Asset request approved", "Your asset request has been approved{{#if employeeName}} for {{employeeName}}{{/if}}.",
            "تمت الموافقة على طلب الأصل", "تمت الموافقة على طلب الأصل{{#if employeeName}} لـ {{employeeName}}{{/if}}."),
        new("request.resolved", "Request {{number}} resolved", "Your request {{number}} has been resolved.{{#if resolution}} {{resolution}}{{/if}}",
            "تم حل الطلب {{number}}", "تم حل طلبك رقم {{number}}.{{#if resolution}} {{resolution}}{{/if}}"),
        new("letter.ready", "Your letter is ready", "Your {{purpose}} letter is ready to download.", "خطابك جاهز", "خطاب {{purpose}} جاهز للتنزيل."),
        new("privacy.request.created", "New data subject request", "A new {{type}} privacy request was submitted and needs review.",
            "طلب خصوصية جديد", "تم تقديم طلب خصوصية جديد ({{type}}) ويحتاج إلى مراجعة."),
        new("privacy.request.closed", "Your privacy request was closed", "Your privacy request has been {{status}}.{{#if reason}} {{reason}}{{/if}}",
            "تم إغلاق طلب الخصوصية", "تم {{status}} طلب الخصوصية الخاص بك.{{#if reason}} {{reason}}{{/if}}"),
        new("privacy.export.ready", "Your data export is ready", "The export of your personal data is ready to download for 7 days.",
            "تصدير بياناتك جاهز", "تصدير بياناتك الشخصية جاهز للتنزيل لمدة 7 أيام."),
        new("billing.payment.failed", "Payment failed", "We could not collect payment for invoice {{invoice}}. Please update your payment method to avoid suspension.",
            "فشل الدفع", "تعذر تحصيل الدفعة للفاتورة {{invoice}}. يرجى تحديث وسيلة الدفع لتجنب إيقاف الخدمة."),
        new("billing.trial.ended", "Your trial has ended", "Your free trial has ended. Choose a plan to keep using WorkIVE.",
            "انتهت الفترة التجريبية", "انتهت فترتك التجريبية المجانية. اختر خطة لمواصلة استخدام WorkIVE."),
        new("billing.trial.ending", "Your trial ends soon", "Your free trial ends on {{date}}. Choose a plan to avoid interruption.",
            "الفترة التجريبية تنتهي قريبًا", "تنتهي فترتك التجريبية في {{date}}. اختر خطة لتجنب الانقطاع."),
        new("billing.suspended", "Account suspended", "Your organisation has been suspended for non-payment. Administrators can still sign in to settle invoices.",
            "تم إيقاف الحساب", "تم إيقاف حساب مؤسستك لعدم السداد. لا يزال بإمكان المسؤولين تسجيل الدخول لتسوية الفواتير."),
    ];

    private static readonly Dictionary<string, Entry> ByCode = All.ToDictionary(e => e.EventCode, StringComparer.OrdinalIgnoreCase);

    public static (string Subject, string Body) Find(string eventCode, string language)
    {
        if (!ByCode.TryGetValue(eventCode, out var e))
            return (string.Join(' ', eventCode.Split('.', '_')), language == "ar" ? "لديك إشعار جديد." : "You have a new notification.");
        return language == "ar" ? (e.SubjectAr, e.BodyAr) : (e.SubjectEn, e.BodyEn);
    }
}
