using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Persistence;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>
/// Marks the no-shows (FR-15): a confirmed booking whose guest has not checked in by the end of the check-in day,
/// by the date of its hotel (NFR-20), becomes NoShow, and a room pre-assigned to it returns to Free (FR-07). The
/// history records the system as the author. Each booking has a short transaction of its own (9.4.3).
/// </summary>
internal sealed class NoShowJob(
    ZatyshokDbContext db,
    IRoomCatalog catalog,
    IRoomInventory inventory,
    TimeProvider time,
    ILogger<NoShowJob> logger) : IScheduledJob
{
    public const string Name = "no-shows";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // The date of a hotel is at most one day ahead of the UTC date (UTC+14), so this finds every candidate; the
        // date of its own hotel then decides.
        var latestToday = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddDays(1);
        var candidates = await db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Confirmed && b.CheckInDate < latestToday)
            .OrderBy(b => b.CheckInDate)
            .Select(b => new { b.Id, b.HotelId, b.CheckInDate })
            .ToListAsync(cancellationToken);
        if (candidates.Count == 0)
        {
            return 0;
        }

        var hotels = (await catalog.GetHotelsAsync(candidates.Select(c => c.HotelId).Distinct().ToList(), cancellationToken))
            .ToDictionary(h => h.Id, h => h.Today);

        var marked = 0;
        foreach (var booking in candidates.Where(c => c.CheckInDate < hotels[c.HotelId]))
        {
            try
            {
                if (await MarkAsync(booking.Id, hotels[booking.HotelId], cancellationToken))
                {
                    marked++;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Booking {BookingId} was not marked as a no-show; the next pass will try again.", booking.Id);
            }
        }

        return marked;
    }

    private Task<bool> MarkAsync(Guid bookingId, DateOnly hotelToday, CancellationToken cancellationToken)
        => db.ExecuteInTransactionAsync(
            async ct =>
            {
                // The front desk may have checked the guest in since the list was read.
                await BookingLock.LockAsync(db, bookingId, ct);
                var booking = await db.Bookings.SingleAsync(b => b.Id == bookingId, ct);
                if (booking.Status != BookingStatus.Confirmed)
                {
                    return false;
                }

                var roomId = booking.RoomId;
                booking.MarkNoShow(hotelToday, time.GetUtcNow().UtcDateTime);
                if (roomId is { } room)
                {
                    await inventory.ReleaseReservedRoomAsync(room, ct);
                }

                await db.SaveChangesAsync(ct);
                logger.LogInformation("Booking {BookingId} marked as a no-show.", bookingId);
                return true;
            },
            ct => db.Bookings.AnyAsync(b => b.Id == bookingId && b.Status == BookingStatus.NoShow, ct),
            cancellationToken);
}
