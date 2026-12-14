using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrenotaConMe.Infrastructure.Persistence;
using PrenotaConMe.Modules.Notifications.Domain;
using PrenotaConMe.Shared.Auth;
using PrenotaConMe.Shared.Hosting;
using PrenotaConMe.Shared.Tenancy;
using PrenotaConMe.Shared.Validation;

namespace PrenotaConMe.Modules.Notifications.WhatsApp;

/// <param name="PhoneNumberId">Null when the business has no WhatsApp number.</param>
/// <param name="OwnToken">The account uses its own token instead of the platform's.</param>
/// <param name="Available">The platform is set up for WhatsApp (app secret and token configured).</param>
/// <param name="WebhookUrl">URL to paste in the Meta app's webhook settings (null without Notifications:PublicUrl).</param>
public sealed record WhatsAppAccountDto(
    string? PhoneNumberId, string? WabaId, string? DisplayPhoneNumber, string? VerifiedName, bool OwnToken, bool Available,
    string? WebhookUrl);

/// <param name="AccessToken">Optional business token; without it the platform token is used (platform admins only).</param>
public sealed record SaveWhatsAppAccountRequest(string PhoneNumberId, string WabaId, string? AccessToken);

/// <param name="PhoneNumber">Business number (digits) to write to; null when the business has no WhatsApp.</param>
public sealed record WhatsAppLinkDto(string? PhoneNumber, bool Linked);

/// <param name="Url">https://wa.me/&lt;number&gt;?text=… with a one-time code, valid 30 minutes.</param>
public sealed record WhatsAppLinkUrlDto(string Url);

/// <summary>F2-04 (business number), F3-01 (Meta webhook) and F3-02 (linking a client's number to their account).</summary>
internal static partial class WhatsAppEndpoints
{
    public const string SignatureHeader = "X-Hub-Signature-256";
    private const int MaxWebhookBytes = 1_000_000;

    public static void Map(IEndpointRouteBuilder group)
    {
        group.MapGet("/whatsapp/account", GetAccountAsync)
            .RequireTenantRole(TenantRole.Admin)
            .WithName("GetWhatsAppAccount");

        group.MapPut("/whatsapp/account", SaveAccountAsync)
            .RequireTenantRole(TenantRole.Admin)
            .WithName("SaveWhatsAppAccount")
            .RequireRateLimiting(RateLimits.Sensitive);

        group.MapDelete("/whatsapp/account", DeleteAccountAsync)
            .RequireTenantRole(TenantRole.Admin)
            .WithName("DeleteWhatsAppAccount");

        group.MapGet("/whatsapp/link", GetLinkAsync)
            .RequireTenant()
            .RequireAuthorization()
            .WithName("GetWhatsAppLink");

        group.MapPost("/whatsapp/link", CreateLinkAsync)
            .RequireTenant()
            .RequireAuthorization()
            .WithName("CreateWhatsAppLink");

        group.MapDelete("/whatsapp/link", DeleteLinkAsync)
            .RequireTenant()
            .RequireAuthorization()
            .WithName("DeleteWhatsAppLink");

        group.MapGet("/whatsapp/webhook", Verify)
            .AllowAnonymous()
            .ExcludeFromDescription();

        group.MapPost("/whatsapp/webhook", WebhookAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    private static async Task<Ok<WhatsAppAccountDto>> GetAccountAsync(
        WhatsAppService whatsApp, IOptions<WhatsAppOptions> options, CancellationToken ct) =>
        TypedResults.Ok(ToDto(await whatsApp.CurrentAccountAsync(ct), whatsApp, options.Value));

    /// <summary>Checks with Meta that the token can see the number, then stores it (one number per business).</summary>
    private static async Task<Results<Ok<WhatsAppAccountDto>, ValidationProblem, ProblemHttpResult>> SaveAccountAsync(
        SaveWhatsAppAccountRequest request, AppDbContext db, WhatsAppService whatsApp, IWhatsAppApi api,
        IOptions<WhatsAppOptions> options, ICurrentUser currentUser, PlatformAdmins platformAdmins, ITenantContext tenant,
        CancellationToken ct)
    {
        var phoneNumberId = request.PhoneNumberId?.Trim() ?? string.Empty;
        var wabaId = request.WabaId?.Trim() ?? string.Empty;
        var ownToken = string.IsNullOrWhiteSpace(request.AccessToken) ? null : request.AccessToken.Trim();

        var errors = new ValidationErrors()
            .AddIf(!IsId(phoneNumberId), "phoneNumberId", "whatsapp.phoneNumberId.invalid")
            .AddIf(!IsId(wabaId), "wabaId", "whatsapp.wabaId.invalid");
        if (!errors.IsValid)
        {
            return errors.ToProblem();
        }

        // The platform token reaches every number of the platform's WhatsApp accounts: only its admins may use it.
        if (ownToken is null && !platformAdmins.IsAdmin(currentUser))
        {
            return new ValidationErrors().Add("accessToken", "whatsapp.token.required").ToProblem();
        }

        var token = ownToken ?? options.Value.AccessToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "whatsapp.notAvailable",
                detail: "WhatsApp:AccessToken is not configured.");
        }

        var number = await api.GetPhoneNumberAsync(token, phoneNumberId, ct);
        if (number is null)
        {
            return new ValidationErrors().Add(ownToken is null ? "phoneNumberId" : "accessToken", "whatsapp.token.invalid").ToProblem();
        }

        var taken = await db.Set<WhatsAppAccount>().IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AnyAsync(a => a.PhoneNumberId == phoneNumberId && a.TenantId != tenant.TenantId, ct);
        if (taken)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "whatsapp.phoneInUse",
                detail: "This number is connected to another business.");
        }

        var account = await whatsApp.CurrentAccountAsync(ct);
        if (account is null)
        {
            account = WhatsAppAccount.Create();
            db.Add(account);
        }
        else if (account.PhoneNumberId != phoneNumberId)
        {
            // Another number: clients must link it again.
            await db.Set<WhatsAppLink>().ExecuteDeleteAsync(ct);
        }

        account.Update(phoneNumberId, wabaId, WhatsAppService.Digits(number.DisplayPhoneNumber), number.VerifiedName,
            ownToken is null ? null : whatsApp.Protect(ownToken));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(ToDto(account, whatsApp, options.Value));
    }

    private static async Task<NoContent> DeleteAccountAsync(AppDbContext db, WhatsAppService whatsApp, CancellationToken ct)
    {
        var account = await whatsApp.CurrentAccountAsync(ct);
        if (account is not null)
        {
            await db.Set<WhatsAppLink>().ExecuteDeleteAsync(ct);
            await db.Set<WhatsAppLinkToken>().ExecuteDeleteAsync(ct);
            db.Remove(account);
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Ok<WhatsAppLinkDto>> GetLinkAsync(
        AppDbContext db, WhatsAppService whatsApp, ICurrentUser currentUser, CancellationToken ct)
    {
        var account = await whatsApp.CurrentAccountAsync(ct);
        if (account is null)
        {
            return TypedResults.Ok(new WhatsAppLinkDto(null, false));
        }

        var userId = await currentUser.GetUserIdAsync(ct);
        return TypedResults.Ok(new WhatsAppLinkDto(account.DisplayPhoneNumber, await db.Set<WhatsAppLink>().AnyAsync(l => l.UserId == userId, ct)));
    }

    private static async Task<Results<Ok<WhatsAppLinkUrlDto>, ProblemHttpResult>> CreateLinkAsync(
        AppDbContext db, WhatsAppService whatsApp, ICurrentUser currentUser, TimeProvider clock, CancellationToken ct)
    {
        var account = await whatsApp.CurrentAccountAsync(ct);
        if (account is null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "whatsapp.notConfigured",
                detail: "This business has no WhatsApp number.");
        }

        var userId = await currentUser.GetUserIdAsync(ct);
        var now = clock.GetUtcNow();
        await db.Set<WhatsAppLinkToken>().Where(t => t.UserId == userId || t.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        var token = WhatsAppLinkToken.Create(userId, now);
        db.Add(token);
        await db.SaveChangesAsync(ct);

        var business = await whatsApp.BusinessAsync(ct);
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture,
            WhatsAppTexts.For(business.DefaultLanguage).LinkRequest, business.Name, token.Code);
        return TypedResults.Ok(new WhatsAppLinkUrlDto($"https://wa.me/{account.DisplayPhoneNumber}?text={Uri.EscapeDataString(text)}"));
    }

    private static async Task<NoContent> DeleteLinkAsync(AppDbContext db, ICurrentUser currentUser, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await db.Set<WhatsAppLink>().Where(l => l.UserId == userId).ExecuteDeleteAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Meta checks the URL once with hub.mode=subscribe and the verify token typed in the app settings.</summary>
    private static Results<ContentHttpResult, ForbidHttpResult> Verify(HttpRequest request, IOptions<WhatsAppOptions> options)
    {
        var q = request.Query;
        var expected = options.Value.VerifyToken;
        return q["hub.mode"] == "subscribe" && !string.IsNullOrEmpty(expected) && q["hub.verify_token"] == expected
            ? TypedResults.Text(q["hub.challenge"].ToString(), "text/plain")
            : TypedResults.Forbid();
    }

    /// <summary>
    /// Called by Meta for every number of the app. The signature proves the call comes from Meta; each message is
    /// handled once (by id) in the tenant of the number that received it, in its own scope. Always 200 once
    /// authenticated, so Meta does not retry.
    /// </summary>
    private static async Task<Results<Ok, UnauthorizedHttpResult, StatusCodeHttpResult>> WebhookAsync(
        HttpRequest request, AppDbContext db, IServiceScopeFactory scopes, IOptions<WhatsAppOptions> options,
        TimeProvider clock, ILoggerFactory loggers, CancellationToken ct)
    {
        if (request.ContentLength > MaxWebhookBytes)
        {
            return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, ct);
        var body = buffer.ToArray();
        if (!WhatsAppService.IsSigned(body, request.Headers[SignatureHeader], options.Value.AppSecret))
        {
            return TypedResults.Unauthorized();
        }

        IReadOnlyList<WhatsAppInbound> messages;
        try
        {
            using var json = JsonDocument.Parse(body);
            messages = WhatsAppInbound.Parse(json.RootElement);
        }
        catch (JsonException)
        {
            return TypedResults.Ok();
        }

        var logger = loggers.CreateLogger(typeof(WhatsAppEndpoints));
        var now = clock.GetUtcNow();
        foreach (var message in messages)
        {
            var account = await db.Set<WhatsAppAccount>().IgnoreQueryFilters([AppDbContext.TenantFilter]).AsNoTracking()
                .SingleOrDefaultAsync(a => a.PhoneNumberId == message.PhoneNumberId, ct);
            if (account is null || !await FirstTimeAsync(db, message.MessageId, now, ct))
            {
                continue;
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ITenantContext>().SetTenant(account.TenantId);
                await scope.ServiceProvider.GetRequiredService<WhatsAppMessageHandler>().HandleAsync(account, message, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogHandlingFailed(logger, ex, account.TenantId);
            }
        }

        return TypedResults.Ok();
    }

    /// <summary>Records the message id; false when it was already handled. Old ids are pruned on the way.</summary>
    private static async Task<bool> FirstTimeAsync(AppDbContext db, string messageId, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = now - WhatsAppInboundMessage.KeptFor;
        await db.Set<WhatsAppInboundMessage>().Where(m => m.ReceivedAt < cutoff).ExecuteDeleteAsync(ct);
        db.Add(WhatsAppInboundMessage.Create(messageId, now));
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return false;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private static WhatsAppAccountDto ToDto(WhatsAppAccount? a, WhatsAppService whatsApp, WhatsAppOptions options) => new(
        a?.PhoneNumberId, a?.WabaId, a?.DisplayPhoneNumber, a?.VerifiedName, a?.ProtectedToken is not null,
        !string.IsNullOrWhiteSpace(options.AppSecret) && !string.IsNullOrWhiteSpace(options.AccessToken),
        whatsApp.PublicUrl("/api/notifications/whatsapp/webhook"));

    private static bool IsId(string id) => id.Length is > 0 and <= 32 && id.All(char.IsAsciiDigit);

    [LoggerMessage(Level = LogLevel.Error, Message = "WhatsApp message for business {TenantId} could not be handled")]
    private static partial void LogHandlingFailed(ILogger logger, Exception exception, Guid tenantId);
}
