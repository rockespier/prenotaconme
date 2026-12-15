using Hangfire;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrenotaConMe.Infrastructure.Persistence;
using PrenotaConMe.Modules.Notifications.Push;
using PrenotaConMe.Modules.Notifications.Reminders;
using PrenotaConMe.Modules.Notifications.Telegram;
using PrenotaConMe.Modules.Notifications.WhatsApp;
using PrenotaConMe.Shared.Notifications;

namespace PrenotaConMe.Modules.Notifications;

/// <summary>
/// Queues durable jobs: one e-mail job per recipient (bookings only), so a retry after an SMTP failure never
/// re-sends the other e-mail, and one push job per user to notify. Enqueueing must not fail the change,
/// which is already committed.
/// </summary>
internal sealed partial class AppointmentNotifier(
    IBackgroundJobClient jobs, AppDbContext db, IOptions<PushOptions> push, IOptions<NotificationOptions> options,
    ILogger<AppointmentNotifier> logger)
    : IAppointmentNotifier
{
    public void Notify(AppointmentChange change, AppointmentNotice notice, Guid? actorUserId)
    {
        try
        {
            if (change == AppointmentChange.Booked)
            {
                jobs.Enqueue<AppointmentEmailJob>(j => j.SendAsync(notice, EmailRecipient.Client, CancellationToken.None));
                jobs.Enqueue<AppointmentEmailJob>(j => j.SendAsync(notice, EmailRecipient.Staff, CancellationToken.None));
            }

            if (notice.ClientUserId is { } clientId && clientId != actorUserId)
            {
                Message(clientId, PushMessages.Build(change, notice, PushAudience.Client),
                    WhatsAppTemplates.For(change, notice, options.Value.PublicUrl));
            }

            if (notice.StaffUserId is { } staffId && staffId != actorUserId)
            {
                Message(staffId, PushMessages.Build(change, notice, PushAudience.Staff), null);
            }
        }
        catch (Exception ex)
        {
            LogEnqueueFailed(logger, ex, change, notice.AppointmentId);
        }
    }

    public async Task RemindAsync(AppointmentNotice notice, CancellationToken cancellationToken)
    {
        if (notice.ClientUserId is not { } clientId || !await ReminderEndpoints.IsEnabledAsync(db, clientId, cancellationToken))
        {
            return;
        }

        jobs.Enqueue<AppointmentEmailJob>(j => j.SendAsync(notice, EmailRecipient.ClientReminder, CancellationToken.None));
        Message(clientId, PushMessages.BuildReminder(notice), WhatsAppTemplates.ForReminder(notice, options.Value.PublicUrl));
    }

    /// <summary>
    /// Push (when configured), Telegram and WhatsApp (those jobs do nothing when the user has not linked a chat).
    /// Staff get no WhatsApp template: outside the 24 h window they rely on push and Telegram.
    /// </summary>
    private void Message(Guid userId, PushNotification message, WhatsAppTemplateMessage? template)
    {
        if (push.Value.Enabled)
        {
            jobs.Enqueue<PushJob>(j => j.SendToUserAsync(userId, message, CancellationToken.None));
        }

        var text = TelegramJob.TextOf(message, options.Value.PublicUrl);
        jobs.Enqueue<TelegramJob>(j => j.SendToUserAsync(userId, text, CancellationToken.None));
        jobs.Enqueue<WhatsAppJob>(j => j.SendToUserAsync(userId, message, template, CancellationToken.None));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not queue the {Change} messages for appointment {AppointmentId}")]
    private static partial void LogEnqueueFailed(ILogger logger, Exception exception, AppointmentChange change, Guid appointmentId);
}
