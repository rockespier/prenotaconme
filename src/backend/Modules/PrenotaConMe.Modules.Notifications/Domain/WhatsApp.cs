using System.Security.Cryptography;
using PrenotaConMe.Shared.Domain;

namespace PrenotaConMe.Modules.Notifications.Domain;

/// <summary>
/// F2-04: the business's WhatsApp number on the Cloud API. One per business. Until Embedded Signup (F5-01) it is
/// set by hand with the platform's token (WhatsApp:AccessToken); a business token, when given, is stored encrypted.
/// </summary>
public sealed class WhatsAppAccount : TenantEntity
{
    private WhatsAppAccount()
    {
    }

    /// <summary>Meta's id of the number: webhooks carry it (metadata.phone_number_id) and messages are sent from it.</summary>
    public string PhoneNumberId { get; private set; } = string.Empty;

    /// <summary>WhatsApp Business Account id (templates live there).</summary>
    public string WabaId { get; private set; } = string.Empty;

    /// <summary>Digits only, with country code (for wa.me links).</summary>
    public string DisplayPhoneNumber { get; private set; } = string.Empty;

    public string? VerifiedName { get; private set; }

    /// <summary>Business token encrypted with ASP.NET Data Protection; null = the platform token.</summary>
    public string? ProtectedToken { get; private set; }

    public static WhatsAppAccount Create() => new();

    public void Update(string phoneNumberId, string wabaId, string displayPhoneNumber, string? verifiedName, string? protectedToken)
    {
        PhoneNumberId = phoneNumberId;
        WabaId = wabaId;
        DisplayPhoneNumber = displayPhoneNumber;
        VerifiedName = verifiedName;
        ProtectedToken = protectedToken;
    }
}

/// <summary>F3-02: a user of the business who writes from this WhatsApp number (proved with a one-time code).</summary>
public sealed class WhatsAppLink : TenantEntity
{
    /// <summary>WhatsApp's customer service window: free-form messages only within 24 h of the client's last one.</summary>
    public static readonly TimeSpan ServiceWindow = TimeSpan.FromHours(24);

    private WhatsAppLink()
    {
    }

    public Guid UserId { get; private set; }

    /// <summary>WhatsApp id of the client (their number, digits only).</summary>
    public string WaId { get; private set; } = string.Empty;

    /// <summary>Last message received from the client: free-form replies are allowed for 24 h after it.</summary>
    public DateTimeOffset? LastInboundAt { get; private set; }

    public static WhatsAppLink Create(Guid userId, string waId, DateTimeOffset now) =>
        new() { UserId = userId, WaId = waId, LastInboundAt = now };

    public void Received(DateTimeOffset at) => LastInboundAt = at;

    public bool InServiceWindow(DateTimeOffset now) => LastInboundAt is { } last && now - last < ServiceWindow;
}

/// <summary>
/// One-time code the client sends to the business number (pre-filled by the wa.me link) to link their WhatsApp.
/// The code proves the account; WhatsApp proves the number.
/// </summary>
public sealed class WhatsAppLinkToken : TenantEntity
{
    public const string Prefix = "PCM-";
    public const int CodeLength = 10;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    /// <summary>No 0/O or 1/I: people may retype it.</summary>
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private WhatsAppLinkToken()
    {
    }

    /// <summary>"PCM-" + 10 characters.</summary>
    public string Code { get; private set; } = string.Empty;

    public Guid UserId { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public static WhatsAppLinkToken Create(Guid userId, DateTimeOffset now) => new()
    {
        Code = Prefix + RandomNumberGenerator.GetString(Alphabet, CodeLength),
        UserId = userId,
        ExpiresAt = now + Lifetime,
    };
}

/// <summary>F3-01: ids of messages already handled (Meta may deliver a webhook more than once). Platform-wide.</summary>
public sealed class WhatsAppInboundMessage
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(7);

    private WhatsAppInboundMessage()
    {
    }

    public string MessageId { get; private set; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; private set; }

    public static WhatsAppInboundMessage Create(string messageId, DateTimeOffset now) => new() { MessageId = messageId, ReceivedAt = now };
}
