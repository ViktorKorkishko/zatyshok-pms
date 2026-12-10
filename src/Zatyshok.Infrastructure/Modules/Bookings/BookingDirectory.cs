using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Bookings.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>The bookings for other modules (<see cref="IBookingDirectory"/>, table 9.6).</summary>
internal sealed class BookingDirectory(ZatyshokDbContext db) : IBookingDirectory
{
    public async Task<BookingInfo?> FindBookingAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        var booking = await db.Bookings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == bookingId, cancellationToken);
        return booking is null ? null : ToInfo(booking);
    }

    public async Task<IReadOnlyList<BookingInfo>> GetBookingsAsync(IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken)
    {
        var ids = bookingIds.Distinct().ToArray();
        return (await db.Bookings.AsNoTracking().Where(b => ids.Contains(b.Id)).ToListAsync(cancellationToken)).Select(ToInfo).ToList();
    }

    public async Task<IReadOnlyList<Guid>> GetHotelBookingIdsAsync(Guid hotelId, CancellationToken cancellationToken)
        => await db.Bookings.AsNoTracking().Where(b => b.HotelId == hotelId).Select(b => b.Id).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<BookingInfo>> GetFrontDeskBookingsAsync(Guid hotelId, DateOnly hotelToday, CancellationToken cancellationToken)
        => (await db.Bookings.AsNoTracking()
                .Where(b => b.HotelId == hotelId
                            && ((b.Status == BookingStatus.Confirmed && b.CheckInDate <= hotelToday) || b.Status == BookingStatus.CheckedIn))
                .OrderBy(b => b.CheckInDate)
                .ThenBy(b => b.Number)
                .ToListAsync(cancellationToken))
            .Select(ToInfo)
            .ToList();

    private static BookingInfo ToInfo(Booking booking) => new(
        booking.Id,
        booking.Number,
        booking.HotelId,
        booking.RoomCategoryId,
        booking.GuestId,
        booking.CorporateClientId,
        booking.RoomId,
        booking.CheckInDate,
        booking.CheckOutDate,
        booking.GuestsCount,
        booking.Status.ToString(),
        booking.TotalPrice,
        booking.Nights.OrderBy(n => n.Night).Select(n => new NightPrice(n.Night, n.Price)).ToList());
}
