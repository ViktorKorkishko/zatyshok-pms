using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Rooms;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Rooms;

/// <summary>Hotels, categories and night prices for other modules (<see cref="IRoomCatalog"/>, table 9.6).</summary>
internal sealed class RoomCatalog(ZatyshokDbContext db, TimeProvider time) : IRoomCatalog
{
    public async Task<ServiceInfo?> FindServiceAsync(Guid serviceId, CancellationToken cancellationToken)
        => await db.Services.AsNoTracking()
            .Where(s => s.Id == serviceId)
            .Select(s => new ServiceInfo(s.Id, s.Name, s.Price, s.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<HotelInfo?> FindHotelAsync(Guid hotelId, CancellationToken cancellationToken)
    {
        var hotel = await db.Hotels.AsNoTracking().SingleOrDefaultAsync(h => h.Id == hotelId, cancellationToken);
        return hotel is null ? null : ToInfo(hotel);
    }

    public async Task<IReadOnlyList<HotelInfo>> GetHotelsAsync(IReadOnlyCollection<Guid> hotelIds, CancellationToken cancellationToken)
    {
        var ids = hotelIds.Distinct().ToArray();
        var hotels = await db.Hotels.AsNoTracking().Where(h => ids.Contains(h.Id)).ToListAsync(cancellationToken);
        return hotels.Select(ToInfo).ToList();
    }

    public async Task<DateTime> GetFreeCancellationUntilUtcAsync(Guid hotelId, DateOnly checkIn, CancellationToken cancellationToken)
    {
        var hotel = await db.Hotels.AsNoTracking().SingleOrDefaultAsync(h => h.Id == hotelId, cancellationToken)
            ?? throw new NotFoundException("Готель не знайдено.");
        return hotel.GetFreeCancellationUntilUtc(checkIn);
    }

    public async Task<IReadOnlyList<HotelInfo>> FindActiveHotelsInCityAsync(string city, CancellationToken cancellationToken)
    {
        // The city is compared by the rule of Cities, the same as in the hotel list (GET /hotels?city=).
        var hotels = await db.Hotels.AsNoTracking()
            .Where(h => h.IsActive)
            .OrderBy(h => h.Name).ThenBy(h => h.Id)
            .ToListAsync(cancellationToken);

        return hotels
            .Where(h => Cities.Same(h.City, city))
            .Select(ToInfo)
            .ToList();
    }

    public async Task<IReadOnlyList<RoomCategoryInfo>> GetCategoriesAsync(CancellationToken cancellationToken)
        => await db.RoomCategories.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new RoomCategoryInfo(c.Id, c.Name, c.Description, c.Capacity, c.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StayPrices>> GetNightPricesAsync(
        IReadOnlyCollection<Guid> hotelIds,
        IReadOnlyCollection<Guid> roomCategoryIds,
        DateOnly checkIn,
        DateOnly checkOut,
        CancellationToken cancellationToken)
    {
        var hotels = hotelIds.ToArray();
        var categories = roomCategoryIds.ToArray();
        var lastNight = checkOut.AddDays(-1);

        var rates = await db.Rates.AsNoTracking()
            .Where(r => hotels.Contains(r.HotelId) && categories.Contains(r.RoomCategoryId))
            // Only the seasonal periods that share a night with the stay: the others price no night of it.
            .Include(r => r.SeasonRates.Where(s => s.StartDate <= lastNight && s.EndDate >= checkIn))
            .ToListAsync(cancellationToken);

        // The prices themselves are the domain rule of Rate (FR-08), the same for search and booking.
        return rates
            .Select(r => new StayPrices(r.HotelId, r.RoomCategoryId, r.GetNightPrices(checkIn, checkOut)))
            .ToList();
    }

    private HotelInfo ToInfo(Hotel hotel) => new(
        hotel.Id,
        hotel.Name,
        hotel.City,
        hotel.Address,
        hotel.IsActive,
        hotel.GetLocalDate(time.GetUtcNow().UtcDateTime),
        hotel.TimeZoneId,
        hotel.Phone,
        hotel.Email,
        hotel.CheckInTime);
}
