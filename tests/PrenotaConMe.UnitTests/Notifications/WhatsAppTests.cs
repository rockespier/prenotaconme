using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrenotaConMe.Modules.Notifications.WhatsApp;

namespace PrenotaConMe.UnitTests.Notifications;

public sealed class WhatsAppTests
{
    [Fact]
    public void Only_bodies_signed_with_the_app_secret_pass()
    {
        var body = "{\"entry\":[]}"u8.ToArray();
        var signature = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("secret"), body));

        Assert.True(WhatsAppService.IsSigned(body, signature, "secret"));
        Assert.False(WhatsAppService.IsSigned(body, signature, "other"));
        Assert.False(WhatsAppService.IsSigned(body, "sha256=zz", "secret"));
        Assert.False(WhatsAppService.IsSigned(body, null, "secret"));
        Assert.False(WhatsAppService.IsSigned(body, signature, null));
    }

    [Fact]
    public void Voice_length_comes_from_the_last_ogg_page()
    {
        var audio = new byte[400];
        "OggS"u8.CopyTo(audio.AsSpan(0));
        "OggS"u8.CopyTo(audio.AsSpan(200));
        BitConverter.GetBytes(48_000L * 75 / 2).CopyTo(audio, 206); // 37.5 s

        Assert.Equal(38, VoiceDuration.Of(audio));
        Assert.Equal(5, VoiceDuration.Of(new byte[10_000])); // not Ogg: estimated from the size
    }

    [Fact]
    public void Webhook_messages_are_read_and_status_updates_ignored()
    {
        const string payload = """
            {"entry":[{"changes":[
              {"value":{"metadata":{"phone_number_id":"111"},"messages":[
                {"from":"393331","id":"m1","type":"text","text":{"body":"ciao"}},
                {"from":"393331","id":"m2","type":"audio","audio":{"id":"a1","voice":true}},
                {"from":"393331","id":"m3","type":"interactive","interactive":{"button_reply":{"title":"Sì"}}},
                {"from":"393331","id":"m4","type":"image","image":{"id":"i1"}}]}},
              {"value":{"metadata":{"phone_number_id":"111"},"statuses":[{"id":"m0","status":"read"}]}}]}]}
            """;

        var messages = WhatsAppInbound.Parse(JsonDocument.Parse(payload).RootElement);

        Assert.Equal(
            [("m1", "ciao", null), ("m2", null, "a1"), ("m3", "Sì", null), ("m4", null, null)],
            messages.Select(m => (m.MessageId, m.Text, m.AudioId)));
        Assert.All(messages, m => Assert.Equal(("111", "393331"), (m.PhoneNumberId, m.From)));
    }
}
