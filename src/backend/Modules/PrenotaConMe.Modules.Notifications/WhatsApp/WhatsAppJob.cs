using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrenotaConMe.Infrastructure.Persistence;
using PrenotaConMe.Modules.Notifications.Domain;
using PrenotaConMe.Modules.Notifications.Push;
using PrenotaConMe.Modules.Notifications.Telegram;
using PrenotaConMe.Shared.Chatbot;

namespace PrenotaConMe.Modules.Notifications.WhatsApp;

/// <summary>
/// Messages on WhatsApp: notifications to a linked user (F2-04/F2-05) and the booking assistant's answers
/// (F3-03/F3-04 over WhatsApp). All no-ops when the business has no account or the user no link.
/// </summary>
public sealed partial class WhatsAppJob(
    AppDbContext db, IWhatsAppApi api, WhatsAppService whatsApp, IChatbot chatbot, ISpeechToText speech,
    IOptions<WhatsAppOptions> options, IOptions<NotificationOptions> notifications, TimeProvider clock,
    ILogger<WhatsAppJob> logger)
{
    /// <summary>Voice notes are about 2 KB a second: anything bigger is far over the 1-minute limit.</summary>
    private const long MaxVoiceBytes = 1_000_000;

    /// <summary>
    /// Same content as the push notification. Within 24 h of the client's last message it goes as free text;
    /// otherwise only as the approved template (WhatsApp:NoticeTemplate), when there is one.
    /// </summary>
    [AutomaticRetry(Attempts = 3)]
    public async Task SendToUserAsync(Guid userId, PushNotification notification, CancellationToken cancellationToken)
    {
        var link = await db.Set<WhatsAppLink>().AsNoTracking().SingleOrDefaultAsync(l => l.UserId == userId, cancellationToken);
        if (link is null || await AccountAsync(cancellationToken) is not { } found)
        {
            return;
        }

        var (account, token) = found;

        var result = WhatsAppSendResult.OutsideWindow;
        if (link.InServiceWindow(clock.GetUtcNow()))
        {
            result = await api.SendTextAsync(token, account.PhoneNumberId, link.WaId,
                TelegramJob.TextOf(notification, notifications.Value.PublicUrl), cancellationToken);
        }

        if (result == WhatsAppSendResult.OutsideWindow && !string.IsNullOrWhiteSpace(options.Value.NoticeTemplate))
        {
            var business = await whatsApp.BusinessAsync(cancellationToken);
            var url = whatsApp.PublicUrl(notification.Url);
            result = await api.SendTemplateAsync(token, account.PhoneNumberId, link.WaId, options.Value.NoticeTemplate,
                WhatsAppService.TemplateLanguage(business.DefaultLanguage),
                [Parameter(notification.Title), Parameter(url is null ? notification.Body : $"{notification.Body} {url}")],
                cancellationToken);
        }

        if (result != WhatsAppSendResult.Sent)
        {
            LogNotSent(logger, userId, result);
        }
    }

    /// <summary>F3-03 over WhatsApp. Not retried: the assistant may already have booked.</summary>
    [AutomaticRetry(Attempts = 0)]
    public async Task ChatAsync(Guid userId, string waId, string text, CancellationToken cancellationToken)
    {
        if (await AccountAsync(cancellationToken) is not { } found)
        {
            return;
        }

        var (account, token) = found;

        var reply = await chatbot.ReplyAsync(new ChatbotMessage("whatsapp", waId, userId, text), cancellationToken);
        if (reply is not null)
        {
            await api.SendTextAsync(token, account.PhoneNumberId, waId, reply, cancellationToken);
        }
    }

    /// <summary>
    /// F3-04 over WhatsApp. WhatsApp does not say how long a voice note is, so it is downloaded (small) and measured;
    /// the chatbot transcribes it only within the chat and business limits (F3-07).
    /// </summary>
    [AutomaticRetry(Attempts = 0)]
    public async Task VoiceAsync(Guid userId, string waId, string mediaId, CancellationToken cancellationToken)
    {
        if (await AccountAsync(cancellationToken) is not { } found)
        {
            return;
        }

        var (account, token) = found;

        byte[]? audio = null;
        try
        {
            if ((await api.GetMediaAsync(token, mediaId, cancellationToken)).FileSize <= MaxVoiceBytes)
            {
                audio = await api.DownloadMediaAsync(token, mediaId, cancellationToken);
            }
        }
        catch (HttpRequestException ex)
        {
            LogVoiceFailed(logger, ex);
        }

        var duration = audio is null ? int.MaxValue : VoiceDuration.Of(audio);
        if (duration > ISpeechToText.MaxDuration.TotalSeconds)
        {
            var business = await whatsApp.BusinessAsync(cancellationToken);
            await api.SendTextAsync(token, account.PhoneNumberId, waId,
                WhatsAppTexts.Format(WhatsAppTexts.For(business.DefaultLanguage).VoiceTooLong, business.Name, null), cancellationToken);
            return;
        }

        var voice = new ChatbotVoice(duration, async ct =>
        {
            try
            {
                using var stream = new MemoryStream(audio!);
                return await speech.TranscribeAsync(stream, "voice.ogg", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogVoiceFailed(logger, ex);
                return null;
            }
        });

        var reply = await chatbot.ReplyAsync(new ChatbotMessage("whatsapp", waId, userId, string.Empty, voice), cancellationToken);
        if (reply is not null)
        {
            await api.SendTextAsync(token, account.PhoneNumberId, waId, reply, cancellationToken);
        }
    }

    private async Task<(WhatsAppAccount Account, string Token)?> AccountAsync(CancellationToken ct)
    {
        var account = await db.Set<WhatsAppAccount>().AsNoTracking().SingleOrDefaultAsync(ct);
        return account is not null && whatsApp.TokenOf(account) is { } token ? (account, token) : null;
    }

    /// <summary>Template parameters may not contain new lines, tabs or more than four spaces in a row.</summary>
    private static string Parameter(string text) =>
        string.Join(' ', text.Split((char[])['\n', '\r', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));

    [LoggerMessage(Level = LogLevel.Information, Message = "WhatsApp notification for user {UserId} not sent: {Result}")]
    private static partial void LogNotSent(ILogger logger, Guid userId, WhatsAppSendResult result);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WhatsApp voice message could not be downloaded or transcribed")]
    private static partial void LogVoiceFailed(ILogger logger, Exception exception);
}
