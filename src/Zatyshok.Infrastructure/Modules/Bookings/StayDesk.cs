using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Bookings.Contracts;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>The changes of a booking at the front desk (<see cref="IStayDesk"/>, table 9.6).</summary>
internal sealed class StayDesk(
    ZatyshokDbContext db,
    IRoomCatalog catalog,
    IRoomInventory inventory,
    ICurrentUser currentUser,
    TimeProvider time) : IStayDesk
{
    public async Task AssignRoomAsync(Guid bookingId, Guid roomId, Guid roomCategoryId, DateOnly hotelToday, CancellationToken cancellationToken)
        => (await FindAsync(bookingId, cancellationToken)).AssignRoom(roomId, roomCategoryId, hotelToday, currentUser.UserId, Now());

    public async Task UnassignRoomAsync(Guid bookingId, CancellationToken cancellationToken)
        => (await FindAsync(bookingId, cancellationToken)).UnassignRoom(currentUser.UserId, Now());

    public async Task UpgradeAsync(Guid bookingId, Guid roomCategoryId, DateOnly hotelToday, string? comment, CancellationToken cancellationToken)
    {
        var booking = await FindAsync(bookingId, cancellationToken);
        var hotel = await catalog.FindHotelAsync(booking.HotelId, cancellationToken) ?? throw new NotFoundException("Готель не знайдено.");
        var category = (await catalog.GetCategoriesAsync(cancellationToken)).SingleOrDefault(c => c.Id == roomCategoryId)
            ?? throw new NotFoundException("Категорію номерів не знайдено.");
        if (category.Capacity < booking.GuestsCount)
        {
            throw new DomainException($"Номери категорії «{category.Name}» не вміщують {booking.GuestsCount} гостей бронювання.");
        }

        // The stay takes a room of the new category on every night (12.8.2): its rate is locked and its rooms counted.
        await inventory.LockRateAsync(hotel.Id, category.Id, cancellationToken);
        await CategoryAvailability.EnsureAvailableAsync(
            db, inventory, hotel, category, booking.CheckInDate, booking.CheckOutDate, booking.Id, cancellationToken);
        booking.UpgradeCategory(category.Id, hotelToday, comment, currentUser.UserId, Now());
    }

    public async Task CheckInAsync(Guid bookingId, Guid roomId, Guid roomCategoryId, DateOnly hotelToday, CancellationToken cancellationToken)
        => (await FindAsync(bookingId, cancellationToken)).CheckIn(roomId, roomCategoryId, hotelToday, currentUser.UserId, Now());

    public async Task<IReadOnlyList<NightPrice>> ShortenStayAsync(
        Guid bookingId, DateOnly newCheckOutDate, DateOnly hotelToday, CancellationToken cancellationToken)
    {
        var booking = await FindAsync(bookingId, cancellationToken);
        booking.ShortenStay(newCheckOutDate, hotelToday, currentUser.UserId, Now());
        return booking.Nights.OrderBy(n => n.Night).Select(n => new NightPrice(n.Night, n.Price)).ToList();
    }

    public async Task CheckOutAsync(Guid bookingId, CancellationToken cancellationToken)
        => (await FindAsync(bookingId, cancellationToken)).CheckOut(currentUser.UserId, Now());

    // Tracked: the change is saved by the caller, together with the room and the invoice. The row is locked first,
    // so a no-show marked by the Worker in the meantime is seen here (BookingLock).
    private async Task<Booking> FindAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        await BookingLock.LockAsync(db, bookingId, cancellationToken);
        return await db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId, cancellationToken)
            ?? throw new NotFoundException("Бронювання не знайдено.");
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;
}
