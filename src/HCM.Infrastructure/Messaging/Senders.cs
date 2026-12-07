using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Domain.Notifications;
using HCM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace HCM.Infrastructure.Messaging;

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "no-reply@workive.local";
    public string FromName { get; set; } = "WorkIVE HCM";
}

/// <summary>SMTP e-mail delivery. With no host configured, messages are written to the log (development).</summary>
public sealed class SmtpEmailSender(Microsoft.Extensions.Options.IOptions<SmtpOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.Host))
        {
            logger.LogInformation("E-mail (not sent, SMTP not configured) to {To}: {Subject}", string.Join(", ", message.To), message.Subject);
            return;
        }
        using var mail = new MailMessage { From = new MailAddress(o.From, o.FromName), Subject = message.Subject, Body = message.HtmlBody, IsBodyHtml = true, BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8 };
        foreach (var to in message.To.Where(t => !string.IsNullOrWhiteSpace(t))) mail.To.Add(to);
        if (mail.To.Count == 0) return;
        foreach (var a in message.Attachments ?? []) mail.Attachments.Add(new Attachment(new MemoryStream(a.Content), a.FileName, a.ContentType));
        using var client = new SmtpClient(o.Host, o.Port) { EnableSsl = o.EnableSsl, DeliveryMethod = SmtpDeliveryMethod.Network, Timeout = 30_000 };
        if (!string.IsNullOrEmpty(o.UserName)) client.Credentials = new NetworkCredential(o.UserName, o.Password);
        await client.SendMailAsync(mail, ct);
    }
}

/// <summary>Twilio-compatible REST messaging for SMS and WhatsApp. Logs only when not configured.</summary>
public sealed class TwilioMessagingSender(HttpClient http, IConfiguration configuration, ILogger<TwilioMessagingSender> logger) : ISmsSender, IWhatsAppSender
{
    Task ISmsSender.SendAsync(string phone, string text, CancellationToken ct) => SendAsync(phone, configuration["Messaging:Twilio:SmsFrom"], text, whatsApp: false, ct);
    Task IWhatsAppSender.SendAsync(string phone, string text, CancellationToken ct) => SendAsync(phone, configuration["Messaging:Twilio:WhatsAppFrom"], text, whatsApp: true, ct);

    private async Task SendAsync(string phone, string? from, string text, bool whatsApp, CancellationToken ct)
    {
        var sid = configuration["Messaging:Twilio:AccountSid"];
        var token = configuration["Messaging:Twilio:AuthToken"];
        if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(token) || string.IsNullOrEmpty(from))
        {
            logger.LogInformation("{Channel} (not sent, provider not configured) to {Phone}", whatsApp ? "WhatsApp" : "SMS", Mask(phone));
            return;
        }
        var to = Normalize(phone);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.twilio.com/2010-04-01/Accounts/{Uri.EscapeDataString(sid)}/Messages.json")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["To"] = whatsApp ? "whatsapp:" + to : to,
                ["From"] = whatsApp && !from.StartsWith("whatsapp:", StringComparison.Ordinal) ? "whatsapp:" + from : from,
                ["Body"] = text.Length > 1500 ? text[..1500] : text
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{sid}:{token}")));
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Messaging provider returned {(int)response.StatusCode}: {Truncate(await response.Content.ReadAsStringAsync(ct), 300)}");
    }

    private static string Normalize(string phone)
    {
        var digits = new string(phone.Where(c => char.IsDigit(c) || c == '+').ToArray());
        return digits.StartsWith('+') ? digits : "+" + digits.TrimStart('0');
    }

    private static string Mask(string phone) => phone.Length <= 4 ? "****" : new string('*', phone.Length - 4) + phone[^4..];
    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n];
}

/// <summary>
/// Web Push (RFC 8030) with VAPID authentication (RFC 8292) and aes128gcm payload encryption (RFC 8291).
/// Expired subscriptions (404/410) are removed.
/// </summary>
public sealed class WebPushSender(HttpClient http, HcmDbContext db, IConfiguration configuration, ILogger<WebPushSender> logger) : IPushSender
{
    public async Task SendAsync(Guid tenantId, Guid userId, string title, string body, string? link, CancellationToken ct)
    {
        var publicKey = configuration["Push:VapidPublicKey"];
        var privateKey = configuration["Push:VapidPrivateKey"];
        if (string.IsNullOrEmpty(publicKey) || string.IsNullOrEmpty(privateKey)) return;
        var subject = configuration["Push:Subject"] ?? "mailto:admin@workive.local";
        var subscriptions = await db.Set<PushSubscription>().IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.UserId == userId && !s.IsDeleted).ToListAsync(ct);
        if (subscriptions.Count == 0) return;
        var payload = JsonSerializer.SerializeToUtf8Bytes(new { title, body, url = link ?? "/" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var gone = new List<Guid>();
        foreach (var s in subscriptions)
        {
            try
            {
                var endpoint = new Uri(s.Endpoint);
                if (endpoint.Scheme != Uri.UriSchemeHttps) continue;
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new ByteArrayContent(WebPushCrypto.Encrypt(payload, Base64UrlEncoder.DecodeBytes(s.P256dh), Base64UrlEncoder.DecodeBytes(s.Auth)))
                };
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                request.Content.Headers.ContentEncoding.Add("aes128gcm");
                request.Headers.TryAddWithoutValidation("TTL", "86400");
                request.Headers.TryAddWithoutValidation("Urgency", "normal");
                var jwt = WebPushCrypto.VapidToken(endpoint.GetLeftPart(UriPartial.Authority), subject, publicKey, privateKey);
                request.Headers.TryAddWithoutValidation("Authorization", $"vapid t={jwt}, k={publicKey}");
                using var response = await http.SendAsync(request, ct);
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                    gone.Add(s.Id);
                else if (!response.IsSuccessStatusCode)
                    logger.LogWarning("Push endpoint returned {Status} for user {UserId}", (int)response.StatusCode, userId);
            }
            catch (Exception ex) when (ex is HttpRequestException or CryptographicException or FormatException or TaskCanceledException)
            {
                logger.LogWarning(ex, "Push delivery failed for user {UserId}", userId);
            }
        }
        if (gone.Count > 0)
            await db.Set<PushSubscription>().IgnoreQueryFilters().Where(x => gone.Contains(x.Id)).ExecuteDeleteAsync(ct);
    }
}

public static class WebPushCrypto
{
    private const int RecordSize = 4096;

    public static byte[] Encrypt(byte[] payload, byte[] uaPublic, byte[] authSecret)
    {
        if (uaPublic.Length != 65 || uaPublic[0] != 0x04) throw new CryptographicException("Invalid subscription key.");
        using var server = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var p = server.ExportParameters(false);
        var asPublic = new byte[65];
        asPublic[0] = 0x04;
        p.Q.X!.CopyTo(asPublic, 1);
        p.Q.Y!.CopyTo(asPublic, 33);
        using var client = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = uaPublic[1..33], Y = uaPublic[33..65] }
        });
        var ecdhSecret = server.DeriveRawSecretAgreement(client.PublicKey);
        var keyInfo = Concat(Encoding.ASCII.GetBytes("WebPush: info\0"), uaPublic, asPublic);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdhSecret, 32, authSecret, keyInfo);
        var salt = RandomNumberGenerator.GetBytes(16);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));
        var plain = new byte[payload.Length + 1];
        payload.CopyTo(plain, 0);
        plain[^1] = 0x02; // last-record padding delimiter
        if (plain.Length + 16 > RecordSize) throw new CryptographicException("Push payload too large.");
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(cek, 16)) aes.Encrypt(nonce, plain, cipher, tag);
        var header = new byte[16 + 4 + 1 + 65];
        salt.CopyTo(header, 0);
        header[16] = 0; header[17] = 0; header[18] = RecordSize >> 8 & 0xFF; header[19] = RecordSize & 0xFF;
        header[20] = 65;
        asPublic.CopyTo(header, 21);
        return Concat(header, cipher, tag);
    }

    public static string VapidToken(string audience, string subject, string publicKeyB64Url, string privateKeyB64Url)
    {
        var pub = Base64UrlEncoder.DecodeBytes(publicKeyB64Url);
        using var ecdsa = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = Base64UrlEncoder.DecodeBytes(privateKeyB64Url),
            Q = new ECPoint { X = pub[1..33], Y = pub[33..65] }
        });
        var header = Base64UrlEncoder.Encode("{\"typ\":\"JWT\",\"alg\":\"ES256\"}");
        var exp = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds();
        var claims = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new Dictionary<string, object> { ["aud"] = audience, ["exp"] = exp, ["sub"] = subject }));
        var signature = ecdsa.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{header}.{claims}.{Base64UrlEncoder.Encode(signature)}";
    }

    /// <summary>Generates a VAPID key pair (base64url public 65-byte point, private 32-byte scalar).</summary>
    public static (string PublicKey, string PrivateKey) GenerateVapidKeys()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ecdsa.ExportParameters(true);
        return (Base64UrlEncoder.Encode(Concat([0x04], p.Q.X!, p.Q.Y!)), Base64UrlEncoder.Encode(p.D!));
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts) { part.CopyTo(result, offset); offset += part.Length; }
        return result;
    }
}
