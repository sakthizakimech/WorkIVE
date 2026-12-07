using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HCM.Application.Common.Abstractions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace HCM.Infrastructure.Services;

internal static class CacheJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>Redis-backed cache. Prefix invalidation uses SCAN over every primary so it works on clusters.</summary>
public sealed class RedisCacheService(IDistributedCache cache, IConnectionMultiplexer redis, IConfiguration configuration, ILogger<RedisCacheService> logger) : ICacheService
{
    private readonly string _instance = configuration["Redis:InstanceName"] ?? "hcm:";

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        try
        {
            var bytes = await cache.GetAsync(key, ct);
            return bytes is null ? default : JsonSerializer.Deserialize<T>(bytes, CacheJson.Options);
        }
        catch (RedisException ex)
        {
            // A cache outage must not take the application down: fall through to the source.
            logger.LogWarning(ex, "Cache read failed for {Key}", key);
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
    {
        try
        {
            await cache.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(value, CacheJson.Options), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, ct);
        }
        catch (RedisException ex)
        {
            logger.LogWarning(ex, "Cache write failed for {Key}", key);
        }
    }

    public async Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan ttl, CancellationToken ct = default)
    {
        var bytes = await SafeGetBytesAsync(key, ct);
        if (bytes is not null) return JsonSerializer.Deserialize<T>(bytes, CacheJson.Options)!;
        var value = await factory(ct);
        if (value is not null) await SetAsync(key, value, ttl, ct);
        return value;
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        try { await cache.RemoveAsync(key, ct); }
        catch (RedisException ex) { logger.LogWarning(ex, "Cache remove failed for {Key}", key); }
    }

    public async Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default)
    {
        try
        {
            var db = redis.GetDatabase();
            var pattern = _instance + EscapeGlob(prefix) + "*";
            foreach (var endpoint in redis.GetEndPoints())
            {
                var server = redis.GetServer(endpoint);
                if (!server.IsConnected || server.IsReplica) continue;
                var batch = new List<RedisKey>(500);
                await foreach (var key in server.KeysAsync(pattern: pattern, pageSize: 500).WithCancellation(ct))
                {
                    batch.Add(key);
                    if (batch.Count == 500) { await db.KeyDeleteAsync(batch.ToArray()); batch.Clear(); }
                }
                if (batch.Count > 0) await db.KeyDeleteAsync(batch.ToArray());
            }
        }
        catch (RedisException ex)
        {
            logger.LogWarning(ex, "Cache prefix invalidation failed for {Prefix}", prefix);
        }
    }

    private async Task<byte[]?> SafeGetBytesAsync(string key, CancellationToken ct)
    {
        try { return await cache.GetAsync(key, ct); }
        catch (RedisException ex) { logger.LogWarning(ex, "Cache read failed for {Key}", key); return null; }
    }

    private static string EscapeGlob(string value) => Regex.Replace(value, @"([\*\?\[\]\\])", @"\$1");
}

/// <summary>In-process cache for single-node / development deployments.</summary>
public sealed class MemoryCacheService(IMemoryCache cache) : ICacheService
{
    private readonly ConcurrentDictionary<string, byte> _keys = new();

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) =>
        Task.FromResult(cache.TryGetValue(key, out var v) && v is T t ? t : default);

    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
    {
        var options = new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl };
        options.RegisterPostEvictionCallback((k, _, _, _) => _keys.TryRemove((string)k, out _));
        cache.Set(key, value, options);
        _keys[key] = 0;
        return Task.CompletedTask;
    }

    public async Task<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan ttl, CancellationToken ct = default)
    {
        if (cache.TryGetValue(key, out var v) && v is T t) return t;
        var value = await factory(ct);
        if (value is not null) await SetAsync(key, value, ttl, ct);
        return value;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        cache.Remove(key);
        _keys.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default)
    {
        foreach (var key in _keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))) { cache.Remove(key); _keys.TryRemove(key, out _); }
        return Task.CompletedTask;
    }
}

/// <summary>
/// AES-256-GCM field encryption. Ciphertext format: "v1:" + base64(keyId(1) | nonce(12) | tag(16) | cipher).
/// Several keys may be configured (Encryption:Keys:{id}) to allow rotation; the active key encrypts, all keys decrypt.
/// </summary>
public sealed class AesFieldEncryptor : IFieldEncryptor
{
    private const string Prefix = "v1:";
    private readonly Dictionary<byte, byte[]> _keys = new();
    private readonly byte _activeKeyId;

    public AesFieldEncryptor(IConfiguration configuration)
    {
        var section = configuration.GetSection("Encryption:Keys");
        foreach (var child in section.GetChildren())
        {
            if (!byte.TryParse(child.Key, out var id) || string.IsNullOrWhiteSpace(child.Value)) continue;
            var key = Convert.FromBase64String(child.Value);
            if (key.Length != 32) throw new InvalidOperationException($"Encryption key {id} must be 32 bytes (base64).");
            _keys[id] = key;
        }
        if (_keys.Count == 0)
        {
            var single = configuration["Encryption:Key"];
            if (string.IsNullOrWhiteSpace(single)) throw new InvalidOperationException("Encryption:Key (base64, 32 bytes) is not configured.");
            var key = Convert.FromBase64String(single);
            if (key.Length != 32) throw new InvalidOperationException("Encryption:Key must be 32 bytes (base64).");
            _keys[1] = key;
        }
        _activeKeyId = byte.TryParse(configuration["Encryption:ActiveKeyId"], out var active) && _keys.ContainsKey(active) ? active : _keys.Keys.Max();
    }

    public string Encrypt(string plain)
    {
        var data = Encoding.UTF8.GetBytes(plain);
        var output = new byte[1 + 12 + 16 + data.Length];
        output[0] = _activeKeyId;
        var nonce = output.AsSpan(1, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_keys[_activeKeyId], 16);
        aes.Encrypt(nonce, data, output.AsSpan(29), output.AsSpan(13, 16), [_activeKeyId]);
        return Prefix + Convert.ToBase64String(output);
    }

    public string Decrypt(string cipher)
    {
        if (!cipher.StartsWith(Prefix, StringComparison.Ordinal)) throw new CryptographicException("Value is not encrypted with a known format.");
        var bytes = Convert.FromBase64String(cipher[Prefix.Length..]);
        if (bytes.Length < 29) throw new CryptographicException("Encrypted value is truncated.");
        if (!_keys.TryGetValue(bytes[0], out var key)) throw new CryptographicException($"Encryption key {bytes[0]} is not available.");
        var plain = new byte[bytes.Length - 29];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(bytes.AsSpan(1, 12), bytes.AsSpan(29), bytes.AsSpan(13, 16), plain, [bytes[0]]);
        return Encoding.UTF8.GetString(plain);
    }
}

/// <summary>
/// Minimal merge-field renderer: {{field}} placeholders, {{#if field}}…{{/if}} blocks (truthy = non-empty and not "false"/"0").
/// Values are substituted verbatim: callers encode them for the target format (HTML-encode for e-mail and letters).
/// </summary>
public sealed partial class TemplateRenderer : ITemplateRenderer
{
    [GeneratedRegex(@"\{\{#if\s+([\w\.]+)\s*\}\}(.*?)(?:\{\{else\}\}(.*?))?\{\{/if\}\}", RegexOptions.Singleline)]
    private static partial Regex IfBlock();
    [GeneratedRegex(@"\{\{\s*([\w\.]+)\s*\}\}")]
    private static partial Regex Field();

    public string Render(string template, IReadOnlyDictionary<string, string> data)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        string previous;
        var result = template;
        var guard = 0;
        do
        {
            previous = result;
            result = IfBlock().Replace(result, m => Truthy(data, m.Groups[1].Value) ? m.Groups[2].Value : m.Groups[3].Value);
        } while (result != previous && ++guard < 10);
        return Field().Replace(result, m => data.TryGetValue(m.Groups[1].Value, out var v) ? v ?? string.Empty : string.Empty);
    }

    private static bool Truthy(IReadOnlyDictionary<string, string> data, string key) =>
        data.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) && v != "0" && !v.Equals("false", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Local disk storage (development / single node). Keys are "{tenant}/{category}/{yyyy}/{MM}/{guid}{ext}".</summary>
public sealed class LocalFileStorage(IConfiguration configuration) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(configuration["Storage:LocalPath"] ?? Path.Combine(AppContext.BaseDirectory, "storage"));

    public async Task<string> SaveAsync(Guid tenantId, string category, string fileName, Stream content, CancellationToken ct)
    {
        var key = StorageKeys.Build(tenantId, category, fileName);
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, ct);
        return key;
    }

    public Task<Stream> OpenAsync(string storageKey, CancellationToken ct)
    {
        var path = Resolve(storageKey);
        if (!File.Exists(path)) throw new FileNotFoundException("Stored file not found.", storageKey);
        return Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));
    }

    public Task DeleteAsync(string storageKey, CancellationToken ct)
    {
        var path = Resolve(storageKey);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    private string Resolve(string key)
    {
        var full = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new UnauthorizedAccessException("Invalid storage key.");
        return full;
    }
}

/// <summary>S3-compatible object storage (AWS S3, MinIO, Cloudflare R2, Azure via gateway) using AWS Signature V4 over HttpClient.</summary>
public sealed class S3FileStorage(HttpClient http, IConfiguration configuration) : IFileStorage
{
    private readonly string _endpoint = (configuration["Storage:S3:Endpoint"] ?? throw new InvalidOperationException("Storage:S3:Endpoint is not configured.")).TrimEnd('/');
    private readonly string _bucket = configuration["Storage:S3:Bucket"] ?? throw new InvalidOperationException("Storage:S3:Bucket is not configured.");
    private readonly string _region = configuration["Storage:S3:Region"] ?? "us-east-1";
    private readonly string _accessKey = configuration["Storage:S3:AccessKey"] ?? throw new InvalidOperationException("Storage:S3:AccessKey is not configured.");
    private readonly string _secretKey = configuration["Storage:S3:SecretKey"] ?? throw new InvalidOperationException("Storage:S3:SecretKey is not configured.");

    public async Task<string> SaveAsync(Guid tenantId, string category, string fileName, Stream content, CancellationToken ct)
    {
        var key = StorageKeys.Build(tenantId, category, fileName);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var body = buffer.ToArray();
        using var request = Sign(HttpMethod.Put, key, body);
        request.Content = new ByteArrayContent(body);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new IOException($"Object storage upload failed ({(int)response.StatusCode}).");
        return key;
    }

    public async Task<Stream> OpenAsync(string storageKey, CancellationToken ct)
    {
        using var request = Sign(HttpMethod.Get, storageKey, []);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { response.Dispose(); throw new FileNotFoundException("Stored file not found.", storageKey); }
        if (!response.IsSuccessStatusCode) { response.Dispose(); throw new IOException($"Object storage download failed ({(int)response.StatusCode})."); }
        var copy = new MemoryStream();
        await response.Content.CopyToAsync(copy, ct);
        response.Dispose();
        copy.Position = 0;
        return copy;
    }

    public async Task DeleteAsync(string storageKey, CancellationToken ct)
    {
        using var request = Sign(HttpMethod.Delete, storageKey, []);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode && response.StatusCode != System.Net.HttpStatusCode.NotFound)
            throw new IOException($"Object storage delete failed ({(int)response.StatusCode}).");
    }

    private HttpRequestMessage Sign(HttpMethod method, string key, byte[] body)
    {
        var now = DateTime.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
        var date = now.ToString("yyyyMMdd");
        var path = "/" + _bucket + "/" + string.Join('/', key.Split('/').Select(Uri.EscapeDataString));
        var uri = new Uri(_endpoint + path);
        var payloadHash = Hex(SHA256.HashData(body));
        var host = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        var canonicalHeaders = $"host:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonical = $"{method.Method}\n{path}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{date}/{_region}/s3/aws4_request";
        var toSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Hex(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}";
        var kDate = HMACSHA256.HashData(Encoding.UTF8.GetBytes("AWS4" + _secretKey), Encoding.UTF8.GetBytes(date));
        var kRegion = HMACSHA256.HashData(kDate, Encoding.UTF8.GetBytes(_region));
        var kService = HMACSHA256.HashData(kRegion, "s3"u8.ToArray());
        var kSigning = HMACSHA256.HashData(kService, "aws4_request"u8.ToArray());
        var signature = Hex(HMACSHA256.HashData(kSigning, Encoding.UTF8.GetBytes(toSign)));
        var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        request.Headers.TryAddWithoutValidation("Authorization", $"AWS4-HMAC-SHA256 Credential={_accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
        return request;
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
}

internal static class StorageKeys
{
    public static string Build(Guid tenantId, string category, string fileName)
    {
        var ext = Path.GetExtension(fileName);
        if (ext.Length > 10 || ext.Any(c => !char.IsLetterOrDigit(c) && c != '.')) ext = "";
        var safeCategory = new string(category.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        if (safeCategory.Length == 0) safeCategory = "misc";
        var now = DateTime.UtcNow;
        return $"{tenantId:N}/{safeCategory}/{now:yyyy}/{now:MM}/{Guid.CreateVersion7():N}{ext.ToLowerInvariant()}";
    }
}
