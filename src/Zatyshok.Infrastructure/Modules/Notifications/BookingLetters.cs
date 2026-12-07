using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Domain.Modules.Guests.Contracts;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>
/// Handlers of the booking events of table 9.7: each queues a letter to the guest in the outbox (FR-39), in the
/// transaction of the booking, so the letter is saved only with the change it tells about (9.4.2). The Worker
/// sends it later (UC-22).
/// <para>
/// No letter is queued when the guest has no email (UC-22 A2), and none for a booking that was never confirmed:
/// such a booking holds no room, and the guest gets the terms once it is confirmed (UC-05 step 6).
/// </para>
/// </summary>
internal sealed class BookingLetters(ZatyshokDbContext db, IGuestDirectory guests, IRoomCatalog catalog)
    : IDomainEventHandler<BookingConfirmed>, IDomainEventHandler<BookingChanged>, IDomainEventHandler<BookingCancelled>
{
    // A booking is confirmed and cancelled at most once, so the key stops a second letter if the event comes
    // again (АР-06). Changes may be many, so their letters have no key.
    public Task HandleAsync(BookingConfirmed domainEvent, CancellationToken cancellationToken)
        => QueueAsync(
            LetterTypes.BookingConfirmed,
            domainEvent.Booking,
            domainEvent.OccurredAtUtc,
            $"{LetterTypes.BookingConfirmed}:{domainEvent.Booking.BookingId}",
            BookingLetterText.Confirmed,
            cancellationToken);

    public Task HandleAsync(BookingChanged domainEvent, CancellationToken cancellationToken)
        => domainEvent.IsConfirmed
            ? QueueAsync(
                LetterTypes.BookingChanged,
                domainEvent.Booking,
                domainEvent.OccurredAtUtc,
                null,
                data => BookingLetterText.Changed(data, domainEvent.ChangedFields),
                cancellationToken)
            : Task.CompletedTask;

    public Task HandleAsync(BookingCancelled domainEvent, CancellationToken cancellationToken)
        => domainEvent.WasConfirmed
            ? QueueAsync(
                LetterTypes.BookingCancelled,
                domainEvent.Booking,
                domainEvent.OccurredAtUtc,
                $"{LetterTypes.BookingCancelled}:{domainEvent.Booking.BookingId}",
                data => BookingLetterText.Cancelled(data, domainEvent.Reason, domainEvent.ByGuest),
                cancellationToken)
            : Task.CompletedTask;

    private async Task QueueAsync(
        string type,
        BookingDetails booking,
        DateTime nowUtc,
        string? deduplicationKey,
        Func<BookingLetterData, Letter> compose,
        CancellationToken cancellationToken)
    {
        var guest = await guests.FindGuestAsync(booking.GuestId, cancellationToken);
        if (string.IsNullOrWhiteSpace(guest?.Email))
        {
            return;
        }

        var hotel = await catalog.FindHotelAsync(booking.HotelId, cancellationToken)
            ?? throw new InvalidOperationException($"Hotel {booking.HotelId} of booking {booking.BookingId} is not found.");
        var category = (await catalog.GetCategoriesAsync(cancellationToken)).SingleOrDefault(c => c.Id == booking.RoomCategoryId)
            ?? throw new InvalidOperationException($"Room category {booking.RoomCategoryId} of booking {booking.BookingId} is not found.");

        var letter = compose(new BookingLetterData(booking, hotel, category.Name, guest, nowUtc));
        db.OutboxMessages.Add(new OutboxMessage(
            type,
            guest.Email,
            letter.Subject,
            letter.Body,
            nowUtc,
            LetterTypes.BookingEntity,
            booking.BookingId,
            deduplicationKey));
    }
}
