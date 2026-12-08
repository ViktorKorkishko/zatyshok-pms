using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Housekeeping;

/// <summary>
/// The cleaning task after a guest's departure (FR-27, UC-13 step 5): made in the transaction of the check-out, in
/// the state New, for the head housekeeper to assign (UC-15). The partial unique index of table 12.17 keeps a room from
/// getting a second unfinished task of this type.
/// </summary>
internal sealed class CleaningAfterDeparture(ZatyshokDbContext db, KnownHotels knownHotels) : IDomainEventHandler<BookingCompleted>
{
    public Task HandleAsync(BookingCompleted domainEvent, CancellationToken cancellationToken)
    {
        knownHotels.Remember(domainEvent.RoomId, domainEvent.Booking.HotelId);
        db.HousekeepingTasks.Add(new HousekeepingTask(
            domainEvent.RoomId,
            HousekeepingTaskType.AfterDeparture,
            domainEvent.OccurredAtUtc,
            bookingId: domainEvent.Booking.BookingId));
        return Task.CompletedTask;
    }
}
