using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Domain.Modules.Housekeeping.Events;
using Zatyshok.Domain.Modules.Identity.Events;
using Zatyshok.Domain.Modules.Notifications.Contracts;
using Zatyshok.Infrastructure.Modules.Notifications.Sending;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>
/// Services of the module «Сповіщення» (table 9.6): the handlers that queue letters in the outbox (table 9.7) and the
/// sending of the queue by the Worker.
/// </summary>
public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        // Read when the first account letter is queued, so a host without account letters needs no addresses.
        services.AddSingleton(s => ClientLinks.From(s.GetRequiredService<IConfiguration>()));

        // Scoped, as the dispatcher resolves the handlers from the scope of the request and its DbContext.
        services.AddScoped<BookingLetters>();
        services.AddScoped<IDomainEventHandler<BookingConfirmed>>(s => s.GetRequiredService<BookingLetters>());
        services.AddScoped<IDomainEventHandler<BookingChanged>>(s => s.GetRequiredService<BookingLetters>());
        services.AddScoped<IDomainEventHandler<BookingCancelled>>(s => s.GetRequiredService<BookingLetters>());

        services.AddScoped<AccountLetters>();
        services.AddScoped<IDomainEventHandler<GuestRegistered>>(s => s.GetRequiredService<AccountLetters>());
        services.AddScoped<IDomainEventHandler<PasswordResetRequested>>(s => s.GetRequiredService<AccountLetters>());
        services.AddScoped<IDomainEventHandler<TemporaryPasswordIssued>>(s => s.GetRequiredService<AccountLetters>());

        // UC-16 A2: the managers learn that a fault left bookings without a room.
        services.AddScoped<IDomainEventHandler<RoomShortageFound>, ShortageLetters>();

        // The delivery of the letters about a booking for its card (UC-20, UC-22 A1).
        services.AddScoped<ILetterLog, LetterLog>();

        // Sending the queue (UC-22): used by the Worker only.
        services.AddOptions<SmtpSettings>().BindConfiguration(SmtpSettings.Section);
        services.AddOptions<OutboxSettings>().BindConfiguration(OutboxSettings.Section);
        services.AddScoped<ILetterSender, SmtpLetterSender>();
        services.AddScoped<OutboxDispatcher>();

        // Table 12.13: the Worker deletes the letters after their retention period.
        services.AddScheduledJob<OutboxRetentionJob>(OutboxRetentionJob.Name);
        return services;
    }
}
