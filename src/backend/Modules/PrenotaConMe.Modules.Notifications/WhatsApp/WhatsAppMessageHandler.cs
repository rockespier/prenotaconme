using System.Text.RegularExpressions;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using PrenotaConMe.Infrastructure.Persistence;
using PrenotaConMe.Modules.Notifications.Domain;
using PrenotaConMe.Shared.Chatbot;

namespace PrenotaConMe.Modules.Notifications.WhatsApp;

/// <summary>
/// F3-01/F3-02: a message to the business number, already in its tenant. A link code links the number to the
/// account that created it; STOP unlinks it; anything else from a linked number goes to the booking assistant in a
/// background job (the webhook must answer Meta quickly). Unlinked numbers are told how to link.
/// </summary>
internal sealed partial class WhatsAppMessageHandler(
    AppDbContext db, IWhatsAppApi api, WhatsAppService whatsApp, IChatbot chatbot, IBackgroundJobClient jobs, TimeProvider clock)
{
    public async Task HandleAsync(WhatsAppAccount account, WhatsAppInbound message, CancellationToken ct)
    {
        if (whatsApp.TokenOf(account) is not { } token)
        {
            return;
        }

        var business = await whatsApp.BusinessAsync(ct);
        var texts = WhatsAppTexts.For(business.DefaultLanguage);
        var myBookings = whatsApp.PublicUrl($"/{business.Slug}/prenotazioni");
        var text = message.Text?.Trim() ?? string.Empty;
        var now = clock.GetUtcNow();
        string reply;

        var link = await db.Set<WhatsAppLink>().SingleOrDefaultAsync(l => l.WaId == message.From, ct);
        if (link is not null)
        {
            link.Received(now);
            await db.SaveChangesAsync(ct);
        }

        if (LinkCode().Match(text) is { Success: true } code)
        {
            reply = await LinkAsync(code.Value.ToUpperInvariant(), message.From, ct)
                ? WhatsAppTexts.Format(texts.Linked, business.Name, null)
                : WhatsAppTexts.Format(texts.InvalidCode, business.Name, myBookings);
        }
        else if (WhatsAppTexts.StopWords.Contains(text, StringComparer.OrdinalIgnoreCase))
        {
            await db.Set<WhatsAppLink>().Where(l => l.WaId == message.From).ExecuteDeleteAsync(ct);
            reply = WhatsAppTexts.Format(texts.Unlinked, business.Name, null);
        }
        else if (text.Length == 0 && message.AudioId is null)
        {
            reply = WhatsAppTexts.Format(texts.Unsupported, business.Name, null);
        }
        else if (!chatbot.IsEnabled)
        {
            reply = WhatsAppTexts.Format(texts.NotYet, business.Name, whatsApp.PublicUrl($"/{business.Slug}"));
        }
        else if (link is not null)
        {
            var (userId, waId) = (link.UserId, link.WaId);
            if (message.AudioId is { } audioId)
            {
                jobs.Enqueue<WhatsAppJob>(j => j.VoiceAsync(userId, waId, audioId, CancellationToken.None));
            }
            else
            {
                jobs.Enqueue<WhatsAppJob>(j => j.ChatAsync(userId, waId, text, CancellationToken.None));
            }

            await api.MarkReadAsync(token, account.PhoneNumberId, message.MessageId, ct);
            return;
        }
        else
        {
            reply = WhatsAppTexts.Format(texts.LinkFirst, business.Name, myBookings);
        }

        await api.SendTextAsync(token, account.PhoneNumberId, message.From, reply, ct);
    }

    /// <summary>One number per user and one user per number: an older link of either side is replaced.</summary>
    private async Task<bool> LinkAsync(string code, string waId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var token = await db.Set<WhatsAppLinkToken>().SingleOrDefaultAsync(t => t.Code == code, ct);
        if (token is null || token.ExpiresAt <= now)
        {
            return false;
        }

        await db.Set<WhatsAppLink>().Where(l => l.WaId == waId || l.UserId == token.UserId).ExecuteDeleteAsync(ct);
        db.ChangeTracker.Clear();
        db.Add(WhatsAppLink.Create(token.UserId, waId, now));
        db.Remove(token);
        await db.SaveChangesAsync(ct);
        return true;
    }

    [GeneratedRegex(@"PCM-[A-Z0-9]{10}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LinkCode();
}
