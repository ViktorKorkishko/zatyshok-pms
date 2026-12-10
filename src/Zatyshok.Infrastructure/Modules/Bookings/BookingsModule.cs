using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Billing.Events;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Bookings.Contracts;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>
/// Services of the module «Бронювання» (table 9.6): the availability search, the bookings of the staff and the guests,
/// the bookings for other modules and the changes of the front desk.
/// </summary>
public static class BookingsModule
{
    public static IServiceCollection AddBookingsModule(this IServiceCollection services)
    {
        // Scoped: one ZatyshokDbContext per request, shared by the services of the request.
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        services.AddScoped<BookingService>();
        services.AddScoped<IBookingDirectory, BookingDirectory>();
        services.AddScoped<IStayDesk, StayDesk>();

        // FR-15: the Worker marks the no-shows.
        services.AddScheduledJob<NoShowJob>(NoShowJob.Name);

        // Table 9.7: a payment of the booking's invoice goes into its history.
        services.AddScoped<IDomainEventHandler<PaymentRecorded>, PaymentHistory>();

        // FR-04: every change of a booking goes to the audit log; the wishes are the guest's personal data (NFR-09).
        services.AddSingleton(AuditedEntity.Of<Booking>(
            b => b.HotelId,
            personalFields: [nameof(Booking.Wishes)],
            skippedFields: [nameof(Booking.UpdatedAtUtc)]));
        return services;
    }
}
