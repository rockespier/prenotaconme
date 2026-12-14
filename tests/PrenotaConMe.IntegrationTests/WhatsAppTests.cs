using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PrenotaConMe.Infrastructure.Persistence;
using PrenotaConMe.Modules.Catalog;
using PrenotaConMe.Modules.Locations;
using PrenotaConMe.Modules.Notifications.WhatsApp;
using PrenotaConMe.Modules.Scheduling;
using PrenotaConMe.Modules.Staff;
using static PrenotaConMe.IntegrationTests.ScriptedChatModel;

namespace PrenotaConMe.IntegrationTests;

/// <summary>F2-04 (business number), F3-01 (Meta webhook), F3-02 (linking) and messages on WhatsApp.</summary>
public sealed class WhatsAppTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
    private const string Token = "valid-business-token";

    private sealed record Setup(TestBusiness Business, HttpClient Anna, string PhoneNumberId, string BusinessNumber);

    /// <summary>Business with a WhatsApp number (its own token) and client Anna, who has one appointment.</summary>
    private async Task<(Setup Setup, AppointmentDto Appointment)> CreateAsync()
    {
        var business = await TestBusiness.CreateAsync(factory);
        var location = (await business.GetAsync<List<LocationDto>>("/api/locations"))[0];
        var haircut = (await business.GetAsync<List<ServiceDto>>("/api/catalog/services")).Single(s => s.Name == "Taglio capelli");
        var created = await business.Owner.PostAsJsonAsync("/api/staff",
            new SaveStaffRequest("Mario", $"mario-{Guid.NewGuid():N}@example.com", true, [location.Id], [haircut.Id]), TestJson.Options);
        var mario = (await created.Content.ReadFromJsonAsync<StaffDto>(TestJson.Options))!.Id;
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        while (day.DayOfWeek != DayOfWeek.Wednesday)
        {
            day = day.AddDays(1);
        }

        (await business.Owner.PutAsJsonAsync($"/api/staff/{mario}/working-hours",
            new[] { new WorkingHoursDto(location.Id, day.DayOfWeek, new TimeOnly(9, 0), new TimeOnly(12, 0)) }, TestJson.Options))
            .EnsureSuccessStatusCode();

        var anna = factory.CreateUserClient($"anna-{business.Slug}", business.Slug);
        var local = day.ToDateTime(new TimeOnly(10, 0));
        var booked = await anna.PostAsJsonAsync("/api/scheduling/appointments",
            new BookAppointmentRequest(location.Id, haircut.Id, mario, new DateTimeOffset(local, Rome.GetUtcOffset(local))), TestJson.Options);
        var appointment = (await booked.Content.ReadFromJsonAsync<AppointmentDto>(TestJson.Options))!;

        var phoneNumberId = Random.Shared.NextInt64(100_000_000, 999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var saved = await business.Owner.PutAsJsonAsync("/api/notifications/whatsapp/account",
            new SaveWhatsAppAccountRequest(phoneNumberId, "123456", Token), TestJson.Options);
        saved.EnsureSuccessStatusCode();
        var account = (await saved.Content.ReadFromJsonAsync<WhatsAppAccountDto>(TestJson.Options))!;
        return (new Setup(business, anna, phoneNumberId, account.DisplayPhoneNumber!), appointment);
    }

    private static string NewNumber() => "39" + Random.Shared.NextInt64(3_000_000_000, 3_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Task<HttpResponseMessage> PostAsync(string body, string? secret = ApiFactory.WhatsAppAppSecret)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/notifications/whatsapp/webhook", UriKind.Relative))
        {
            Content = new ByteArrayContent(bytes) { Headers = { { "Content-Type", "application/json" } } },
        };
        if (secret is not null)
        {
            request.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), bytes)));
        }

        return factory.CreateClient().SendAsync(request);
    }

    private static string Message(string phoneNumberId, string from, object message) => JsonSerializer.Serialize(new
    {
        @object = "whatsapp_business_account",
        entry = new[]
        {
            new
            {
                id = "123456",
                changes = new[]
                {
                    new
                    {
                        field = "messages",
                        value = new { messaging_product = "whatsapp", metadata = new { phone_number_id = phoneNumberId }, messages = new[] { message } },
                    },
                },
            },
        },
    });

    private static object Text(string body, string? id = null) =>
        new { id = id ?? $"wamid.{Guid.NewGuid():N}", type = "text", text = new { body } };

    private Task<HttpResponseMessage> SendTextAsync(Setup s, string from, string body, string? id = null) =>
        PostAsync(Message(s.PhoneNumberId, from, Merge(from, Text(body, id))));

    /// <summary>Adds "from" to a message object.</summary>
    private static Dictionary<string, object> Merge(string from, object message)
    {
        var d = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(message))!;
        d["from"] = from;
        return d;
    }

    private async Task LinkAsync(Setup s, HttpClient user, string number)
    {
        var link = await user.PostAsync(new Uri("/api/notifications/whatsapp/link", UriKind.Relative), null);
        var url = (await link.Content.ReadFromJsonAsync<WhatsAppLinkUrlDto>(TestJson.Options))!.Url;
        Assert.StartsWith($"https://wa.me/{s.BusinessNumber}?text=", url, StringComparison.Ordinal);
        var text = Uri.UnescapeDataString(url[(url.IndexOf("?text=", StringComparison.Ordinal) + 6)..]);
        (await SendTextAsync(s, number, text)).EnsureSuccessStatusCode();
        await factory.WhatsApp.WaitForAsync(number, 1);
    }

    [Fact]
    public async Task Meta_verifies_the_webhook_with_the_verify_token()
    {
        var client = factory.CreateClient();

        var ok = await client.GetAsync(new Uri(
            $"/api/notifications/whatsapp/webhook?hub.mode=subscribe&hub.verify_token={ApiFactory.WhatsAppVerifyToken}&hub.challenge=42", UriKind.Relative));
        var wrong = await client.GetAsync(new Uri(
            "/api/notifications/whatsapp/webhook?hub.mode=subscribe&hub.verify_token=nope&hub.challenge=42", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal("42", await ok.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
    }

    [Fact]
    public async Task Client_links_the_number_and_gets_appointment_changes_there_once_per_message()
    {
        var (s, appointment) = await CreateAsync();
        var number = NewNumber();

        var before = await s.Anna.GetFromJsonAsync<WhatsAppLinkDto>("/api/notifications/whatsapp/link", TestJson.Options);
        await LinkAsync(s, s.Anna, number);
        var after = await s.Anna.GetFromJsonAsync<WhatsAppLinkDto>("/api/notifications/whatsapp/link", TestJson.Options);
        (await s.Business.Owner.PostAsync(new Uri($"/api/scheduling/calendar/appointments/{appointment.Id}/cancel", UriKind.Relative), null))
            .EnsureSuccessStatusCode();
        var messages = await factory.WhatsApp.WaitForAsync(number, 2);

        Assert.Equal(s.BusinessNumber, before!.PhoneNumber);
        Assert.False(before.Linked);
        Assert.True(after!.Linked);
        Assert.StartsWith("✅", messages[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("Appuntamento annullato\n", messages[1].Text, StringComparison.Ordinal);
        Assert.EndsWith($"{ApiFactory.PublicUrl}/{s.Business.Slug}/prenotazioni", messages[1].Text, StringComparison.Ordinal);
        Assert.All(messages, m => Assert.Equal((Token, s.PhoneNumberId), (m.Token, m.From)));
    }

    [Fact]
    public async Task Webhook_needs_the_signature_and_a_repeated_message_is_handled_once()
    {
        var (s, _) = await CreateAsync();
        var number = NewNumber();
        var body = Message(s.PhoneNumberId, number, Merge(number, Text("ciao", "wamid.same")));

        var unsigned = await PostAsync(body, secret: null);
        var forged = await PostAsync(body, secret: "wrong");
        (await PostAsync(body)).EnsureSuccessStatusCode();
        (await PostAsync(body)).EnsureSuccessStatusCode();
        var replies = await factory.WhatsApp.WaitForAsync(number, 1);
        await Task.Delay(300);

        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        var reply = Assert.Single(factory.WhatsApp.Sent, m => m.To == number);
        Assert.Contains("collega prima il tuo account", reply.Text, StringComparison.Ordinal);
        Assert.Contains($"/{s.Business.Slug}/prenotazioni", replies[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Linked_client_chats_with_the_assistant_by_text_and_voice_and_stop_unlinks()
    {
        var (s, _) = await CreateAsync();
        var number = NewNumber();
        await LinkAsync(s, s.Anna, number);
        factory.ChatModel.Reset();
        factory.ChatModel.Script(Say("Abbiamo taglio e barba."), Say("Ti aspettiamo mercoledì."));
        factory.WhatsApp.Media["media-1"] = Encoding.UTF8.GetBytes("posso venire mercoledì?");

        (await SendTextAsync(s, number, "che servizi avete?")).EnsureSuccessStatusCode();
        await factory.WhatsApp.WaitForAsync(number, 2);
        (await PostAsync(Message(s.PhoneNumberId, number,
            Merge(number, new { id = $"wamid.{Guid.NewGuid():N}", type = "audio", audio = new { id = "media-1", voice = true } }))))
            .EnsureSuccessStatusCode();
        var replies = await factory.WhatsApp.WaitForAsync(number, 3);
        (await SendTextAsync(s, number, "STOP")).EnsureSuccessStatusCode();
        await factory.WhatsApp.WaitForAsync(number, 4);
        var after = await s.Anna.GetFromJsonAsync<WhatsAppLinkDto>("/api/notifications/whatsapp/link", TestJson.Options);

        Assert.Equal("Abbiamo taglio e barba.", replies[1].Text);
        Assert.Equal("Ti aspettiamo mercoledì.", replies[2].Text);
        Assert.Contains(factory.ChatModel.Calls, c => c.Conversation.Any(t => t.Text == "posso venire mercoledì?"));
        Assert.False(after!.Linked);
    }

    [Fact]
    public async Task Outside_the_24_hour_window_notifications_use_the_template()
    {
        var (s, appointment) = await CreateAsync();
        var number = NewNumber();
        await LinkAsync(s, s.Anna, number);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlAsync(
                $"UPDATE whatsapp_links SET last_inbound_at = now() - interval '2 days' WHERE wa_id = {number}");
        }

        (await s.Business.Owner.PostAsync(new Uri($"/api/scheduling/calendar/appointments/{appointment.Id}/cancel", UriKind.Relative), null))
            .EnsureSuccessStatusCode();
        var messages = await factory.WhatsApp.WaitForAsync(number, 2);

        Assert.Equal($"{ApiFactory.WhatsAppTemplate}/it", messages[1].Template);
        Assert.Equal("Appuntamento annullato", messages[1].Parameters[0]);
        Assert.DoesNotContain('\n', messages[1].Parameters[1]);
        Assert.EndsWith($"{ApiFactory.PublicUrl}/{s.Business.Slug}/prenotazioni", messages[1].Parameters[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Account_is_checked_with_meta_admin_only_and_the_platform_token_is_for_platform_admins()
    {
        var (s, _) = await CreateAsync();
        var other = await TestBusiness.CreateAsync(factory);

        var badToken = await s.Business.Owner.PutAsJsonAsync("/api/notifications/whatsapp/account",
            new SaveWhatsAppAccountRequest("987654", "123456", "nope"), TestJson.Options);
        var noToken = await other.Owner.PutAsJsonAsync("/api/notifications/whatsapp/account",
            new SaveWhatsAppAccountRequest("987654", "123456", null), TestJson.Options);
        var taken = await other.Owner.PutAsJsonAsync("/api/notifications/whatsapp/account",
            new SaveWhatsAppAccountRequest(s.PhoneNumberId, "123456", Token), TestJson.Options);
        var forbidden = await s.Anna.GetAsync(new Uri("/api/notifications/whatsapp/account", UriKind.Relative));
        var account = await s.Business.GetAsync<WhatsAppAccountDto>("/api/notifications/whatsapp/account");
        (await s.Business.Owner.DeleteAsync(new Uri("/api/notifications/whatsapp/account", UriKind.Relative))).EnsureSuccessStatusCode();
        var gone = await s.Anna.GetFromJsonAsync<WhatsAppLinkDto>("/api/notifications/whatsapp/link", TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, badToken.StatusCode);
        Assert.Contains("whatsapp.token.required", await noToken.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.True(account.OwnToken);
        Assert.True(account.Available);
        Assert.Equal($"{ApiFactory.PublicUrl}/api/notifications/whatsapp/webhook", account.WebhookUrl);
        Assert.Null(gone!.PhoneNumber);
    }
}
