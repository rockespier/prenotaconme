using System.Collections.Concurrent;
using PrenotaConMe.Modules.Notifications.WhatsApp;

namespace PrenotaConMe.IntegrationTests;

/// <summary>
/// Replaces the WhatsApp Cloud API. Tokens starting with "valid" see every number; its display number is
/// "+39 02 " + the id. Recipients starting with "0" are undeliverable; those in <see cref="OutsideWindow"/> refuse free text.
/// </summary>
public sealed class FakeWhatsAppApi : IWhatsAppApi
{
    public sealed record SentMessage(string Token, string From, string To, string? Text, string? Template, IReadOnlyList<string> Parameters);

    public ConcurrentQueue<SentMessage> Sent { get; } = new();

    public ConcurrentBag<string> OutsideWindow { get; } = [];

    /// <summary>Voice media: id → bytes.</summary>
    public ConcurrentDictionary<string, byte[]> Media { get; } = new();

    public Task<WhatsAppPhoneNumber?> GetPhoneNumberAsync(string token, string phoneNumberId, CancellationToken cancellationToken) =>
        Task.FromResult(token.StartsWith("valid", StringComparison.Ordinal)
            ? new WhatsAppPhoneNumber("+39 02 " + phoneNumberId, "Test business")
            : null);

    public Task<WhatsAppSendResult> SendTextAsync(string token, string phoneNumberId, string to, string text, CancellationToken cancellationToken)
    {
        if (to.StartsWith('0'))
        {
            return Task.FromResult(WhatsAppSendResult.Undeliverable);
        }

        if (OutsideWindow.Contains(to))
        {
            return Task.FromResult(WhatsAppSendResult.OutsideWindow);
        }

        Sent.Enqueue(new SentMessage(token, phoneNumberId, to, text, null, []));
        return Task.FromResult(WhatsAppSendResult.Sent);
    }

    public Task<WhatsAppSendResult> SendTemplateAsync(
        string token, string phoneNumberId, string to, string template, string language, IReadOnlyList<string> parameters,
        CancellationToken cancellationToken)
    {
        Sent.Enqueue(new SentMessage(token, phoneNumberId, to, null, $"{template}/{language}", parameters));
        return Task.FromResult(WhatsAppSendResult.Sent);
    }

    public Task MarkReadAsync(string token, string phoneNumberId, string messageId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<WhatsAppMedia> GetMediaAsync(string token, string mediaId, CancellationToken cancellationToken) =>
        Task.FromResult(new WhatsAppMedia("audio/ogg; codecs=opus", Media.TryGetValue(mediaId, out var b) ? b.Length : 0));

    public Task<byte[]> DownloadMediaAsync(string token, string mediaId, CancellationToken cancellationToken) =>
        Task.FromResult(Media.TryGetValue(mediaId, out var b) ? b : []);

    /// <summary>Waits up to 30 s (see <see cref="FakeTelegramApi.WaitForAsync"/>).</summary>
    public async Task<IReadOnlyList<SentMessage>> WaitForAsync(string to, int count)
    {
        for (var i = 0; i < 600; i++)
        {
            var found = Sent.Where(m => m.To == to).ToList();
            if (found.Count >= count)
            {
                return found;
            }

            await Task.Delay(50);
        }

        return Sent.Where(m => m.To == to).ToList();
    }
}
