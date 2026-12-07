using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Events;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>Services of the module «Сповіщення» (table 9.6): the handlers that queue letters in the outbox (table 9.7).</summary>
public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services)
    {
        // Scoped, as the dispatcher resolves the handlers from the scope of the request and its DbContext.
        services.AddScoped<BookingLetters>();
        services.AddScoped<IDomainEventHandler<BookingConfirmed>>(s => s.GetRequiredService<BookingLetters>());
        services.AddScoped<IDomainEventHandler<BookingChanged>>(s => s.GetRequiredService<BookingLetters>());
        services.AddScoped<IDomainEventHandler<BookingCancelled>>(s => s.GetRequiredService<BookingLetters>());
        return services;
    }
}
