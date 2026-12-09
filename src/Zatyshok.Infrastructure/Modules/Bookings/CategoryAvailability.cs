using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>
/// The check that a pair «hotel – category» has a free room on every night of a period (listing 12.1), shared by the
/// bookings of the staff and the upgrade at check-in. The caller holds the rate lock of the pair (12.8.2).
/// </summary>
internal static class CategoryAvailability
{
    /// <exception cref="NoAvailabilityException">A night of the period has no free room.</exception>
    public static async Task EnsureAvailableAsync(
        ZatyshokDbContext db,
        IRoomInventory inventory,
        HotelInfo hotel,
        RoomCategoryInfo category,
        DateOnly checkIn,
        DateOnly checkOut,
        Guid? excludedBookingId,
        CancellationToken cancellationToken)
    {
        var rooms = (await inventory.GetSellableRoomsAsync([hotel.Id], [category.Id], cancellationToken)).SingleOrDefault();
        var booked = await BookedRooms.CountPerNightAsync(db, [hotel.Id], [category.Id], checkIn, checkOut, cancellationToken, excludedBookingId);
        var freeRooms = AvailabilityCalculator.FreeRoomsPerNight(
            rooms?.Count ?? 0, booked.GetValueOrDefault((hotel.Id, category.Id)) ?? new Dictionary<DateOnly, int>(), checkIn, checkOut);

        if (AvailabilityCalculator.AvailableRooms(freeRooms) < 1)
        {
            var night = freeRooms.First(n => n.FreeRooms < 1).Night;
            throw new NoAvailabilityException(
                $"У готелі «{hotel.Name}» немає вільних номерів категорії «{category.Name}» на ніч з {night:dd.MM.yyyy} на {night.AddDays(1):dd.MM.yyyy}. "
                + "Оберіть інші дати або категорію.");
        }
    }
}
