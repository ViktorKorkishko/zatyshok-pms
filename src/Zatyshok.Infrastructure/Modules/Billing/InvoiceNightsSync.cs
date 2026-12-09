using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Billing;

/// <summary>
/// The dates or the category of a booking with a prepayment changed (UC-06, FR-31): the accommodation lines of its
/// invoice follow the nights in the same transaction (table 9.7). A booking without an invoice, or a change of the
/// guests or the wishes, has nothing to sync.
/// </summary>
internal sealed class InvoiceNightsSync(ZatyshokDbContext db, KnownHotels knownHotels, TimeProvider time) : IDomainEventHandler<BookingChanged>
{
    // The fields of BookingChanged that change the nights or their prices.
    private static readonly string[] NightFields = ["CheckInDate", "CheckOutDate", "TotalPrice"];

    public async Task HandleAsync(BookingChanged domainEvent, CancellationToken cancellationToken)
    {
        var booking = domainEvent.Booking;
        if (!domainEvent.ChangedFields.Intersect(NightFields).Any()
            || await InvoiceLock.FindInvoiceIdAsync(db, booking.BookingId, cancellationToken) is not { } invoiceId)
        {
            return;
        }

        knownHotels.Remember(booking.BookingId, booking.HotelId);
        knownHotels.Remember(invoiceId, booking.HotelId);
        var invoice = await InvoiceLock.LockAndLoadAsync(db, invoiceId, cancellationToken);
        invoice.SyncAccommodation(domainEvent.Nights, time.GetUtcNow().UtcDateTime);
    }
}
