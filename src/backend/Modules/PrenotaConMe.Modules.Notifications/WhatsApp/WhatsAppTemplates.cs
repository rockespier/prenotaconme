using System.Globalization;
using PrenotaConMe.Shared.Notifications;

namespace PrenotaConMe.Modules.Notifications.WhatsApp;

/// <summary>An approved template and its body parameters, sent when the client is outside the 24 h window.</summary>
public sealed record WhatsAppTemplateMessage(string Name, string Language, string[] Parameters);

/// <summary>
/// F2-05: one utility template per appointment event, each approved on Meta in it/es/en under the same name.
/// Fixed wording with specific parameters keeps Meta from reclassifying them as marketing. All four take the
/// same five body parameters: business, service, date and time, staff member, link to the client's bookings.
/// Announcements and handoff alerts have no template: outside the window they only go by push, e-mail and Telegram.
/// </summary>
public static class WhatsAppTemplates
{
    public const string Booked = "appuntamento_confermato";
    public const string Rescheduled = "appuntamento_spostato";
    public const string Cancelled = "appuntamento_annullato";
    public const string Reminder = "promemoria_appuntamento";

    public static WhatsAppTemplateMessage For(AppointmentChange change, AppointmentNotice notice, string? publicUrl) =>
        Build(change switch
        {
            AppointmentChange.Booked => Booked,
            AppointmentChange.Rescheduled => Rescheduled,
            _ => Cancelled,
        }, notice, publicUrl);

    public static WhatsAppTemplateMessage ForReminder(AppointmentNotice notice, string? publicUrl) =>
        Build(Reminder, notice, publicUrl);

    private static WhatsAppTemplateMessage Build(string name, AppointmentNotice n, string? publicUrl)
    {
        var language = WhatsAppService.TemplateLanguage(n.Language);
        var culture = CultureInfo.GetCultureInfo(language switch
        {
            "es" => "es-ES",
            "en" => "en-GB",
            _ => "it-IT",
        });
        var local = TimeZoneInfo.ConvertTime(n.StartsAt, TimeZoneInfo.FindSystemTimeZoneById(n.TimeZone));
        var path = $"/{n.BusinessSlug}/prenotazioni";
        var link = string.IsNullOrWhiteSpace(publicUrl) ? path : publicUrl.TrimEnd('/') + path;

        return new WhatsAppTemplateMessage(name, language,
            [n.BusinessName, n.ServiceName, local.ToString("dddd d MMMM, HH:mm", culture), n.StaffName, link]);
    }
}
