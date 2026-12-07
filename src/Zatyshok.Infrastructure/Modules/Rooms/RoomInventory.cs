using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Rooms;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Rooms;

/// <summary>The room inventory for other modules (<see cref="IRoomInventory"/>, table 9.6).</summary>
internal sealed class RoomInventory(ZatyshokDbContext db) : IRoomInventory
{
    public Task LockRateAsync(Guid hotelId, Guid roomCategoryId, CancellationToken cancellationToken)
        => RateLock.LockAsync(db, hotelId, roomCategoryId, cancellationToken);

    public async Task ReleaseReservedRoomAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.SingleOrDefaultAsync(r => r.Id == roomId, cancellationToken)
            ?? throw new NotFoundException("Номер не знайдено.");
        room.Release();
    }

    public async Task<IReadOnlyList<SellableRooms>> GetSellableRoomsAsync(
        IReadOnlyCollection<Guid> hotelIds, IReadOnlyCollection<Guid> roomCategoryIds, CancellationToken cancellationToken)
    {
        var hotels = hotelIds.ToArray();
        var categories = roomCategoryIds.ToArray();

        // The rule of listing 12.1: "IsActive" AND "Status" <> 'OutOfOrder'.
        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => hotels.Contains(r.HotelId) && categories.Contains(r.RoomCategoryId)
                        && r.IsActive && r.Status != RoomStatus.OutOfOrder)
            // The common amenities keep the order of the first room, so the rooms come in a fixed order:
            // without ORDER BY PostgreSQL returns them in any order, e.g. an updated row last.
            .OrderBy(r => r.Number).ThenBy(r => r.Id)
            .Select(r => new { r.HotelId, r.RoomCategoryId, r.Amenities })
            .ToListAsync(cancellationToken);

        // Counted here rather than with GROUP BY in SQL, because the amenities of the rooms are compared
        // as lists. A city has a few hotels with tens of rooms each (at most 2000 in the network, NFR-15).
        return rooms
            .GroupBy(r => (r.HotelId, r.RoomCategoryId))
            .Select(g => new SellableRooms(g.Key.HotelId, g.Key.RoomCategoryId, g.Count(), CommonAmenities(g.Select(r => r.Amenities))))
            .ToList();
    }

    /// <summary>
    /// Amenities found in every list, in the order of the first list (the room with the lowest number). A
    /// room keeps them as text separated by commas (12.1.2), e.g. "Wi-Fi, кондиціонер, телевізор"; case and
    /// spaces do not matter.
    /// </summary>
    private static IReadOnlyList<string> CommonAmenities(IEnumerable<string?> lists)
    {
        List<string>? common = null;
        foreach (var list in lists)
        {
            var amenities = (list ?? string.Empty)
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            common = common is null
                ? amenities
                : common.Where(a => amenities.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        return common ?? [];
    }
}
