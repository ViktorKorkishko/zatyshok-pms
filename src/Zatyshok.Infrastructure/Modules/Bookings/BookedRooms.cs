using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>
/// The «booked» part of listing 12.1, shared by the availability search and the booking operations: how many
/// bookings in the statuses that take a room (confirmed, checked in) include each night of [checkIn, checkOut).
/// The nights are counted from BookingNights, one row per night of a booking.
/// </summary>
internal static class BookedRooms
{
    /// <summary>The counts for every pair of <paramref name="hotelIds"/> × <paramref name="categoryIds"/> at once.</summary>
    /// <param name="excludedBookingId">
    /// A booking whose own nights do not count: a changed booking frees its old dates for its new ones (UC-06, step 3).
    /// </param>
    public static async Task<Dictionary<(Guid HotelId, Guid RoomCategoryId), IReadOnlyDictionary<DateOnly, int>>> CountPerNightAsync(
        ZatyshokDbContext db,
        IReadOnlyCollection<Guid> hotelIds,
        IReadOnlyCollection<Guid> categoryIds,
        DateOnly checkIn,
        DateOnly checkOut,
        CancellationToken cancellationToken,
        Guid? excludedBookingId = null)
    {
        var hotels = hotelIds.ToArray();
        var categories = categoryIds.ToArray();
        var statuses = AvailabilityCalculator.StatusesThatTakeRooms.ToArray();
        var excluded = excludedBookingId ?? Guid.Empty;

        var rows = await db.BookingNights.AsNoTracking()
            .Where(n => hotels.Contains(n.Booking.HotelId)
                        && categories.Contains(n.Booking.RoomCategoryId)
                        && statuses.Contains(n.Booking.Status)
                        && n.BookingId != excluded
                        // The period condition repeats the night condition below, but it lets PostgreSQL
                        // pick the bookings by the index IX_Bookings_Availability, as in listing 12.1.
                        && n.Booking.CheckInDate < checkOut && n.Booking.CheckOutDate > checkIn
                        && n.Night >= checkIn && n.Night < checkOut)
            .GroupBy(n => new { n.Booking.HotelId, n.Booking.RoomCategoryId, n.Night })
            .Select(g => new { g.Key.HotelId, g.Key.RoomCategoryId, g.Key.Night, Bookings = g.Count() })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => (r.HotelId, r.RoomCategoryId))
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<DateOnly, int>)g.ToDictionary(r => r.Night, r => r.Bookings));
    }
}
