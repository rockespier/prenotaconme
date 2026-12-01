using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PrenotaConMe.Infrastructure.Persistence;
using PrenotaConMe.Modules.Notifications.Domain;
using PrenotaConMe.Shared.Tenancy;

namespace PrenotaConMe.Modules.Notifications.WhatsApp;

/// <summary>Tokens, the current business's account and the links WhatsApp messages point to.</summary>
public sealed class WhatsAppService(
    AppDbContext db, IDataProtectionProvider protection, ITenantContext tenant, ITenantDirectory tenants,
    IOptions<WhatsAppOptions> whatsApp, IOptions<NotificationOptions> notifications)
{
    public const string TokenPurpose = "PrenotaConMe.WhatsApp.AccessToken";

    private readonly IDataProtector _protector = protection.CreateProtector(TokenPurpose);

    public string Protect(string token) => _protector.Protect(token);

    /// <summary>The account's own token, else the platform token; null when there is neither.</summary>
    public string? TokenOf(WhatsAppAccount account) =>
        account.ProtectedToken is { } protectedToken ? _protector.Unprotect(protectedToken)
        : string.IsNullOrWhiteSpace(whatsApp.Value.AccessToken) ? null
        : whatsApp.Value.AccessToken;

    public Task<WhatsAppAccount?> CurrentAccountAsync(CancellationToken ct) => db.Set<WhatsAppAccount>().SingleOrDefaultAsync(ct);

    public async Task<TenantSummary> BusinessAsync(CancellationToken ct)
    {
        var id = tenant.TenantId!.Value;
        return (await tenants.GetByIdsAsync([id], ct))[id];
    }

    public string? PublicUrl(string path) =>
        string.IsNullOrWhiteSpace(notifications.Value.PublicUrl) ? null : notifications.Value.PublicUrl.TrimEnd('/') + path;

    /// <summary>Template language codes Meta uses for the business languages.</summary>
    public static string TemplateLanguage(string language) => language.ToLowerInvariant() switch
    {
        "es" => "es",
        "en" => "en",
        _ => "it",
    };

    /// <summary>Digits only (Meta shows "+1 555-176-6403"; wa.me and wa_id use "15551766403").</summary>
    public static string Digits(string phone) => new(phone.Where(char.IsAsciiDigit).ToArray());

    /// <summary>X-Hub-Signature-256 = "sha256=" + hex HMAC-SHA256 of the raw body with the app secret.</summary>
    public static bool IsSigned(byte[] body, string? header, string? appSecret)
    {
        const string prefix = "sha256=";
        if (string.IsNullOrEmpty(appSecret) || header is null || !header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        byte[] given;
        try
        {
            given = Convert.FromHexString(header[prefix.Length..]);
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), body);
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }
}

/// <summary>A message a client sent to a business number. Text also covers quick-reply buttons.</summary>
public sealed record WhatsAppInbound(string PhoneNumberId, string MessageId, string From, string Type, string? Text, string? AudioId)
{
    /// <summary>The "messages" of a webhook call (status updates and other fields are ignored).</summary>
    public static IReadOnlyList<WhatsAppInbound> Parse(JsonElement payload)
    {
        var result = new List<WhatsAppInbound>();
        if (!payload.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var change in changes.EnumerateArray())
            {
                if (!change.TryGetProperty("value", out var value)
                    || !value.TryGetProperty("metadata", out var metadata)
                    || !metadata.TryGetProperty("phone_number_id", out var phoneId)
                    || !value.TryGetProperty("messages", out var messages)
                    || messages.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var m in messages.EnumerateArray())
                {
                    var id = Str(m, "id");
                    var from = Str(m, "from");
                    var type = Str(m, "type") ?? string.Empty;
                    if (id is null || from is null)
                    {
                        continue;
                    }

                    var text = type switch
                    {
                        "text" => m.TryGetProperty("text", out var t) ? Str(t, "body") : null,
                        "button" => m.TryGetProperty("button", out var b) ? Str(b, "text") : null,
                        "interactive" => m.TryGetProperty("interactive", out var i)
                            ? (i.TryGetProperty("button_reply", out var br) ? Str(br, "title")
                                : i.TryGetProperty("list_reply", out var lr) ? Str(lr, "title") : null)
                            : null,
                        _ => null,
                    };
                    var audioId = type == "audio" && m.TryGetProperty("audio", out var a) ? Str(a, "id") : null;
                    result.Add(new WhatsAppInbound(phoneId.GetString() ?? string.Empty, id, from, type, text, audioId));
                }
            }
        }

        return result;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}

/// <summary>Length of a voice note, read from the Ogg container WhatsApp uses (Opus, 48 kHz granule).</summary>
public static class VoiceDuration
{
    private static readonly byte[] Capture = "OggS"u8.ToArray();

    /// <summary>Seconds, rounded up. Other formats are estimated from the size (about 16 kbit/s).</summary>
    public static int Of(ReadOnlySpan<byte> audio)
    {
        var last = audio.LastIndexOf(Capture);
        if (last >= 0 && last + 14 <= audio.Length)
        {
            var granule = BitConverter.ToInt64(audio.Slice(last + 6, 8));
            if (granule > 0)
            {
                return (int)Math.Ceiling(granule / 48_000d);
            }
        }

        return (int)Math.Ceiling(audio.Length / 2_000d);
    }
}
