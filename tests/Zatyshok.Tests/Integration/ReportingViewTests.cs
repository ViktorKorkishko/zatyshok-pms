using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Rooms;

namespace Zatyshok.Tests.Integration;

/// <summary>
/// The views of the "reporting" schema (12.8.3, listings 12.3 and 12.4), created by the migration
/// ReportingViewsAndAuditGuard as SQL because the EF model does not describe them; ReportingStayRevenue takes the
/// revenue from the stays only and adds the inventory of the hotels.
/// </summary>
[Trait("Category", "Integration")]
public class ReportingViewTests(PostgresDatabaseFixture database) : IClassFixture<PostgresDatabaseFixture>
{
    [Theory]
    [InlineData("reporting.v_category_availability_daily")]
    [InlineData("reporting.v_hotel_occupancy_daily")]
    [InlineData("reporting.v_hotel_inventory")]
    public async Task ViewCanBeQueried(string view)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand($"SELECT * FROM {view} LIMIT 10", connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
        }
    }

    [Fact]
    public async Task AvailabilityStartsAtTheHotelsDateAndKeepsACategoryWithAllRoomsOutOfOrder()
    {
        await using var db = database.CreateDbContext();

        // Standard: two working rooms. Suite: its only room is out of order, but the category is
        // still sold (it has a rate) and has a confirmed booking for tonight and the next night.
        var hotel = await TestData.CreateHotelAsync(db, roomCount: 2);
        var suite = TestData.NewCategory("Suite");
        var suiteRoom = TestData.NewRoom(hotel.Hotel, suite, "301");
        suiteRoom.MarkOutOfOrder();
        db.RoomCategories.Add(suite);
        db.Rates.Add(new Rate { HotelId = hotel.Hotel.Id, RoomCategoryId = suite.Id, BasePricePerNight = 6000m });
        db.Rooms.Add(suiteRoom);

        // Two nights, so that the first night of the view is booked even if local midnight passes
        // before the query and the view starts a day later.
        var kyivToday = hotel.Today;
        var suiteBooking = TestData.NewBooking(hotel.Hotel, suite, hotel.Guest, kyivToday, nights: 2);
        suiteBooking.Confirm(null, DateTime.UtcNow);
        db.Bookings.Add(suiteBooking);
        await db.SaveChangesAsync();

        var rows = await ReadAvailabilityAsync(hotel.Hotel.Id);

        // 366 nights per category, starting at the current date in Europe/Kyiv (NFR-20): the date
        // before the query, or the next one if the test ran across local midnight.
        var firstNight = rows.Min(r => r.Night);
        Assert.Contains(firstNight, new[] { kyivToday, kyivToday.AddDays(1) });
        Assert.Equal(366, rows.Count(r => r.CategoryId == hotel.Category.Id));
        Assert.Equal(366, rows.Count(r => r.CategoryId == suite.Id));

        var standardTonight = rows.Single(r => r.CategoryId == hotel.Category.Id && r.Night == firstNight);
        Assert.Equal((2L, 0L, 2L), (standardTonight.RoomsTotal, standardTonight.RoomsBooked, standardTonight.RoomsFree));

        // No sellable rooms and one booking: a shortage the manager must see (UC-16 A2).
        var suiteTonight = rows.Single(r => r.CategoryId == suite.Id && r.Night == firstNight);
        Assert.Equal((0L, 1L, -1L), (suiteTonight.RoomsTotal, suiteTonight.RoomsBooked, suiteTonight.RoomsFree));
    }

    [Fact]
    public async Task OccupancyCountsCheckedInRoomsAndInvoiceRevenue()
    {
        await using var db = database.CreateDbContext();
        var hotel = await TestData.CreateHotelAsync(db, roomCount: 2);
        var room = hotel.Rooms[0];

        var today = hotel.Today;
        var booking = TestData.NewBooking(hotel, today, nights: 2);
        booking.Confirm(null, DateTime.UtcNow);
        booking.CheckIn(room.Id, room.RoomCategoryId, today, null, DateTime.UtcNow);
        room.Occupy(reservedForThisBooking: false);
        db.Bookings.Add(booking);

        var invoice = new Invoice(booking.Id, null, TestData.Nights(booking.CheckInDate, 2), DateTime.UtcNow);
        var service = new Service { Name = $"Сніданок {TestData.Unique()}", Price = 350m };
        db.Services.Add(service);
        invoice.AddItem(service.Id, service.Name, booking.CheckInDate, quantity: 2, service.Price, null, DateTime.UtcNow);
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        await using var connection = await database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT rooms_in_inventory, rooms_occupied, occupancy_pct, room_revenue, service_revenue
            FROM reporting.v_hotel_occupancy_daily
            WHERE hotel_id = @hotelId AND night = @night
            """,
            connection);
        command.Parameters.AddWithValue("hotelId", hotel.Hotel.Id);
        command.Parameters.AddWithValue("night", booking.CheckInDate);
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(2L, reader.GetInt64(0));
        Assert.Equal(1L, reader.GetInt64(1));
        Assert.Equal(50.00m, reader.GetDecimal(2));
        Assert.Equal(TestData.Price, reader.GetDecimal(3));
        Assert.Equal(700m, reader.GetDecimal(4));
        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task RevenueComesOnlyFromStaysAndIncludesTheDepartureDay()
    {
        await using var db = database.CreateDbContext();
        var hotel = await TestData.CreateHotelAsync(db, roomCount: 2);
        var room = hotel.Rooms[0];
        var today = hotel.Today;

        // A one-night stay with breakfast on the departure day, when the hotel has no occupied room.
        var stay = TestData.NewBooking(hotel, today);
        stay.Confirm(null, DateTime.UtcNow);
        stay.CheckIn(room.Id, room.RoomCategoryId, today, null, DateTime.UtcNow);
        room.Occupy(reservedForThisBooking: false);
        var stayInvoice = new Invoice(stay.Id, null, TestData.Nights(today, 1), DateTime.UtcNow);
        var service = new Service { Name = $"Сніданок {TestData.Unique()}", Price = 350m };
        db.Services.Add(service);
        stayInvoice.AddItem(service.Id, service.Name, stay.CheckOutDate, quantity: 1, service.Price, null, DateTime.UtcNow);

        // A prepaid booking cancelled later: its invoice is not voided, but nobody stayed.
        var cancelled = TestData.NewBooking(hotel, today.AddDays(5), nights: 2);
        cancelled.Confirm(null, DateTime.UtcNow);
        var cancelledInvoice = new Invoice(cancelled.Id, null, TestData.Nights(cancelled.CheckInDate, 2), DateTime.UtcNow);
        cancelled.Cancel("Змінилися плани", byGuest: false, null, DateTime.UtcNow);

        db.Bookings.AddRange(stay, cancelled);
        db.Invoices.AddRange(stayInvoice, cancelledInvoice);
        await db.SaveChangesAsync();

        var rows = await ReadOccupancyAsync(hotel.Hotel.Id);

        Assert.Equal(
            [
                new OccupancyRow(today, 2, 1, 50.00m, TestData.Price, 0m),
                new OccupancyRow(today.AddDays(1), 2, 0, 0.00m, 0m, 350m),
            ],
            rows);
    }

    [Fact]
    public async Task InventoryCountsTheActiveRoomsOfEveryHotel()
    {
        await using var db = database.CreateDbContext();
        var hotel = await TestData.CreateHotelAsync(db, roomCount: 3);
        hotel.Rooms[0].MarkOutOfOrder();
        var retired = await db.Rooms.SingleAsync(r => r.Id == hotel.Rooms[2].Id);
        retired.Deactivate();
        var empty = TestData.NewHotel();
        db.Hotels.Add(empty);
        await db.SaveChangesAsync();

        await using var connection = await database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT hotel_id, hotel_name, rooms_in_inventory FROM reporting.v_hotel_inventory WHERE hotel_id IN (@a, @b) ORDER BY rooms_in_inventory DESC",
            connection);
        command.Parameters.AddWithValue("a", hotel.Hotel.Id);
        command.Parameters.AddWithValue("b", empty.Id);
        var rows = new List<(Guid, string, long)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetGuid(0), reader.GetString(1), reader.GetInt64(2)));
        }

        // The room out of order still counts (FR-35); the deactivated one does not.
        Assert.Equal([(hotel.Hotel.Id, hotel.Hotel.Name, 2L), (empty.Id, empty.Name, 0L)], rows);
    }

    private async Task<List<OccupancyRow>> ReadOccupancyAsync(Guid hotelId)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT night, rooms_in_inventory, rooms_occupied, occupancy_pct, room_revenue, service_revenue
            FROM reporting.v_hotel_occupancy_daily
            WHERE hotel_id = @hotelId
            ORDER BY night
            """,
            connection);
        command.Parameters.AddWithValue("hotelId", hotelId);

        var rows = new List<OccupancyRow>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new OccupancyRow(
                reader.GetFieldValue<DateOnly>(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetDecimal(3),
                reader.GetDecimal(4),
                reader.GetDecimal(5)));
        }

        return rows;
    }

    private async Task<List<AvailabilityRow>> ReadAvailabilityAsync(Guid hotelId)
    {
        await using var connection = await database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT room_category_id, night, rooms_total, rooms_booked, rooms_free
            FROM reporting.v_category_availability_daily
            WHERE hotel_id = @hotelId
            """,
            connection);
        command.Parameters.AddWithValue("hotelId", hotelId);

        var rows = new List<AvailabilityRow>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new AvailabilityRow(
                reader.GetGuid(0),
                reader.GetFieldValue<DateOnly>(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                reader.GetInt64(4)));
        }

        return rows;
    }

    private sealed record OccupancyRow(DateOnly Night, long RoomsInInventory, long RoomsOccupied, decimal OccupancyPct, decimal RoomRevenue, decimal ServiceRevenue);

    private sealed record AvailabilityRow(Guid CategoryId, DateOnly Night, long RoomsTotal, long RoomsBooked, long RoomsFree);
}
