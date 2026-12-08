using Microsoft.EntityFrameworkCore;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>
/// Locks the row of a booking until the end of the transaction (SELECT … FOR UPDATE), for the changes of its status
/// that two processes may make at the same moment: the front desk checks the guest in after midnight while the Worker
/// marks the same booking as a no-show (FR-15, FR-19). The one that comes second waits and then reads the status the
/// first one wrote, so a booking cannot become both.
/// </summary>
internal static class BookingLock
{
    public static Task LockAsync(ZatyshokDbContext db, Guid bookingId, CancellationToken cancellationToken)
        => db.Database.ExecuteSqlAsync($"""SELECT 1 FROM bookings."Bookings" WHERE "Id" = {bookingId} FOR UPDATE""", cancellationToken);
}
