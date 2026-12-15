using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace PrenotaConMe.Modules.Notifications.WhatsApp;

/// <summary>"WhatsApp" configuration section (secrets in user-secrets / appsettings.Production.json, never in the repo).</summary>
public sealed class WhatsAppOptions
{
    /// <summary>Meta app secret: signs every webhook call (X-Hub-Signature-256). Without it the webhook refuses all calls.</summary>
    public string? AppSecret { get; set; }

    /// <summary>Token typed in the Meta app's webhook settings; Meta sends it back once to verify the URL.</summary>
    public string? VerifyToken { get; set; }

    /// <summary>Platform token (system user, or the 24 h test token) used for accounts without their own token.</summary>
    public string? AccessToken { get; set; }

    public string GraphVersion { get; set; } = "v23.0";

    /// <summary>
    /// F2-05: the appointment templates (<see cref="WhatsAppTemplates"/>) are approved on Meta, so appointment
    /// messages to clients who have not written in the last 24 h go out as templates. False: they are skipped
    /// and only push / e-mail / Telegram go out.
    /// </summary>
    public bool Templates { get; set; }
}

public sealed record WhatsAppPhoneNumber(string DisplayPhoneNumber, string? VerifiedName);

/// <summary>A media file announced in a message (voice notes are downloaded only within the limits).</summary>
public sealed record WhatsAppMedia(string MimeType, long FileSize);

public enum WhatsAppSendResult
{
    Sent,

    /// <summary>131047: more than 24 h since the client's last message; only a template may be sent.</summary>
    OutsideWindow,

    /// <summary>The number cannot receive it (not on WhatsApp, blocked the business, not a test recipient…).</summary>
    Undeliverable,
}

/// <summary>The WhatsApp Cloud API calls the app makes (https://developers.facebook.com/docs/whatsapp/cloud-api).</summary>
public interface IWhatsAppApi
{
    /// <summary>Null when the token cannot see that number.</summary>
    Task<WhatsAppPhoneNumber?> GetPhoneNumberAsync(string token, string phoneNumberId, CancellationToken cancellationToken);

    Task<WhatsAppSendResult> SendTextAsync(string token, string phoneNumberId, string to, string text, CancellationToken cancellationToken);

    Task<WhatsAppSendResult> SendTemplateAsync(
        string token, string phoneNumberId, string to, string template, string language, IReadOnlyList<string> parameters,
        CancellationToken cancellationToken);

    /// <summary>Blue ticks and "typing…" for up to 25 s (best effort, never throws).</summary>
    Task MarkReadAsync(string token, string phoneNumberId, string messageId, CancellationToken cancellationToken);

    Task<WhatsAppMedia> GetMediaAsync(string token, string mediaId, CancellationToken cancellationToken);

    Task<byte[]> DownloadMediaAsync(string token, string mediaId, CancellationToken cancellationToken);
}

/// <summary>Graph API over plain HttpClient; the token goes in the Authorization header, never in the URL.</summary>
internal sealed class HttpWhatsAppApi(HttpClient http, IOptions<WhatsAppOptions> options) : IWhatsAppApi
{
    private const string Graph = "https://graph.facebook.com/";

    private static readonly int[] OutsideWindowCodes = [131047];

    /// <summary>Recipient cannot get it: unknown number, not a test recipient, blocked, or a non-WhatsApp user.</summary>
    private static readonly int[] UndeliverableCodes = [131026, 131030, 131045, 131050, 133010];

    public async Task<WhatsAppPhoneNumber?> GetPhoneNumberAsync(string token, string phoneNumberId, CancellationToken cancellationToken)
    {
        if (!IsId(phoneNumberId))
        {
            return null;
        }

        var (status, json, _) = await CallAsync(HttpMethod.Get, token, $"{phoneNumberId}?fields=display_phone_number,verified_name", null, cancellationToken);
        if (status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return null;
        }

        EnsureOk(status, "phone number", null);
        var display = json.GetProperty("display_phone_number").GetString() ?? string.Empty;
        return new WhatsAppPhoneNumber(display, json.TryGetProperty("verified_name", out var name) ? name.GetString() : null);
    }

    public Task<WhatsAppSendResult> SendTextAsync(string token, string phoneNumberId, string to, string text, CancellationToken cancellationToken) =>
        SendAsync(token, phoneNumberId, new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to,
            type = "text",
            text = new { body = text, preview_url = false },
        }, cancellationToken);

    public Task<WhatsAppSendResult> SendTemplateAsync(
        string token, string phoneNumberId, string to, string template, string language, IReadOnlyList<string> parameters,
        CancellationToken cancellationToken) =>
        SendAsync(token, phoneNumberId, new
        {
            messaging_product = "whatsapp",
            recipient_type = "individual",
            to,
            type = "template",
            template = new
            {
                name = template,
                language = new { code = language },
                components = new[] { new { type = "body", parameters = parameters.Select(p => new { type = "text", text = p }).ToArray() } },
            },
        }, cancellationToken);

    public async Task MarkReadAsync(string token, string phoneNumberId, string messageId, CancellationToken cancellationToken)
    {
        try
        {
            await CallAsync(HttpMethod.Post, token, $"{phoneNumberId}/messages",
                new { messaging_product = "whatsapp", status = "read", message_id = messageId, typing_indicator = new { type = "text" } },
                cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            // Only a hint for the client.
        }
    }

    public async Task<WhatsAppMedia> GetMediaAsync(string token, string mediaId, CancellationToken cancellationToken)
    {
        var (status, json, code) = await CallAsync(HttpMethod.Get, token, IsId(mediaId) ? mediaId : "invalid", null, cancellationToken);
        EnsureOk(status, "media", code);
        return new WhatsAppMedia(
            json.TryGetProperty("mime_type", out var mime) ? mime.GetString() ?? string.Empty : string.Empty,
            json.TryGetProperty("file_size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0);
    }

    public async Task<byte[]> DownloadMediaAsync(string token, string mediaId, CancellationToken cancellationToken)
    {
        var (status, json, code) = await CallAsync(HttpMethod.Get, token, IsId(mediaId) ? mediaId : "invalid", null, cancellationToken);
        EnsureOk(status, "media", code);

        // The media URL is short-lived and needs the same bearer token.
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(json.GetProperty("url").GetString()!));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken);
        EnsureOk(response.StatusCode, "media download", null);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    private async Task<WhatsAppSendResult> SendAsync(string token, string phoneNumberId, object body, CancellationToken cancellationToken)
    {
        var (status, _, code) = await CallAsync(HttpMethod.Post, token, $"{phoneNumberId}/messages", body, cancellationToken);
        if (code is { } c && OutsideWindowCodes.Contains(c))
        {
            return WhatsAppSendResult.OutsideWindow;
        }

        if (code is { } u && UndeliverableCodes.Contains(u))
        {
            return WhatsAppSendResult.Undeliverable;
        }

        EnsureOk(status, "send", code);
        return WhatsAppSendResult.Sent;
    }

    private async Task<(HttpStatusCode Status, JsonElement Json, int? ErrorCode)> CallAsync(
        HttpMethod method, string token, string path, object? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, new Uri($"{Graph}{options.Value.GraphVersion}/{path}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await http.SendAsync(request, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        int? code = json.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("code", out var c) && c.TryGetInt32(out var n)
            ? n
            : null;
        return (response.StatusCode, json.RootElement.Clone(), code);
    }

    private static void EnsureOk(HttpStatusCode status, string what, int? code)
    {
        if ((int)status is < 200 or >= 300)
        {
            throw new HttpRequestException($"WhatsApp {what} failed with {(int)status} (error {code}).", null, status);
        }
    }

    /// <summary>Meta ids are numeric: avoids sending a path or a query as an id.</summary>
    private static bool IsId(string id) => id.Length is > 0 and <= 32 && id.All(char.IsAsciiDigit);
}
