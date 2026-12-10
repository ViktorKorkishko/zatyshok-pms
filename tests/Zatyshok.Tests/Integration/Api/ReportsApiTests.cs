using System.Net;
using Zatyshok.Api.Modules.Reporting;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Modules.Reporting;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// The occupancy and revenue reports (FR-35, FR-36, UC-24): the figures of a hotel by day and by month, the network
/// with the comparison of hotels, the hotel scope and the roles of each report, and the period rules.
/// </summary>
[Trait("Category", "Integration")]
public class ReportsApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Occupancy = "/api/v1/reports/occupancy";
    private const string Revenue = "/api/v1/reports/revenue";

    [Fact]
    public async Task HotelReportsCountTheStayByDay()
    {
        var (hotel, today) = await CreateHotelWithStayAsync();
        var query = $"?hotelId={hotel.Hotel.Id}&from={today:yyyy-MM-dd}&to={today.AddDays(2):yyyy-MM-dd}";

        var occupancy = await (await api.Client.GetAsync(Occupancy + query)).ReadAsync<OccupancyReportResponse>();
        Assert.Equal((hotel.Hotel.Id, ReportGrouping.Day), (occupancy.HotelId, occupancy.GroupBy));
        Assert.Equal(
            [(today, 2L, 1L, 50.00m), (today.AddDays(1), 2L, 1L, 50.00m), (today.AddDays(2), 2L, 0L, 0.00m)],
            occupancy.Periods.Select(p => (p.Start, p.Figures.AvailableRoomNights, p.Figures.OccupiedRoomNights, p.Figures.OccupancyPct!.Value)));
        Assert.Equal((6L, 2L, 33.33m), (occupancy.Total.AvailableRoomNights, occupancy.Total.OccupiedRoomNights, occupancy.Total.OccupancyPct));

        var revenue = await (await api.Client.GetAsync(Revenue + query)).ReadAsync<RevenueReportResponse>();
        var total = revenue.Total;
        Assert.Equal((5000m, 350m, 5350m), (total.RoomRevenue, total.ServiceRevenue, total.TotalRevenue));
        Assert.Equal((2500m, 833.33m), (total.AverageDailyRate, total.RevPar));
        Assert.Null(revenue.Periods[2].Figures.AverageDailyRate);
        var line = Assert.Single(revenue.Hotels);
        Assert.Equal((hotel.Hotel.Id, hotel.Hotel.Name, 5350m), (line.HotelId, line.HotelName, line.Figures.TotalRevenue));
    }

    [Fact]
    public async Task MonthsAreCutAtTheEdgesOfThePeriod()
    {
        var (hotel, _) = await CreateHotelWithStayAsync();

        var report = await (await api.Client.GetAsync($"{Occupancy}?hotelId={hotel.Hotel.Id}&from=2027-01-20&to=2027-03-05&groupBy=Month"))
            .ReadAsync<OccupancyReportResponse>();

        Assert.Equal(
            [
                (new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 31), 24L),
                (new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), 56L),
                (new DateOnly(2027, 3, 1), new DateOnly(2027, 3, 5), 10L),
            ],
            report.Periods.Select(p => (p.Start, p.End, p.Figures.AvailableRoomNights)));
    }

    [Fact]
    public async Task NetworkReportComparesTheHotels()
    {
        var (hotel, today) = await CreateHotelWithStayAsync();

        var report = await (await api.Client.GetAsync($"{Revenue}?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}")).ReadAsync<RevenueReportResponse>();

        Assert.Null(report.HotelId);
        Assert.Contains(report.Hotels, h => h.HotelId == Seed.Lviv && h.HotelName == "Затишок Львів");
        Assert.Equal(5000m / 2, report.Hotels.Single(h => h.HotelId == hotel.Hotel.Id).Figures.RoomRevenue);
        Assert.Equal(report.Hotels.Sum(h => h.Figures.AvailableRoomNights), report.Total.AvailableRoomNights);
        Assert.Equal(report.Hotels.Sum(h => h.Figures.TotalRevenue), report.Total.TotalRevenue);
        Assert.Equal(report.Total.TotalRevenue, Assert.Single(report.Periods).Figures.TotalRevenue);
    }

    [Fact]
    public async Task HotelUserSeesOnlyTheOwnHotel()
    {
        var manager = ClientWithRoles(Seed.Lviv, RoleCodes.HotelManager);

        var own = await (await manager.GetAsync($"{Revenue}?from=2027-03-01&to=2027-03-31")).ReadAsync<RevenueReportResponse>();
        Assert.Equal(Seed.Lviv, own.HotelId);
        Assert.Equal(Seed.Lviv, Assert.Single(own.Hotels).HotelId);

        await Problem.ReadAsync(await manager.GetAsync($"{Revenue}?hotelId={Seed.Kyiv}&from=2027-03-01&to=2027-03-31"), HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(RoleCodes.ReservationAgent, HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData(RoleCodes.Accountant, HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData(RoleCodes.Receptionist, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task EachReportHasItsRoles(string role, HttpStatusCode occupancy, HttpStatusCode revenue)
    {
        var client = ClientWithRoles(Seed.Lviv, role);
        const string query = "?from=2027-03-01&to=2027-03-02";

        await (await client.GetAsync(Occupancy + query)).AssertStatusAsync(occupancy);
        await (await client.GetAsync(Revenue + query)).AssertStatusAsync(revenue);
    }

    [Theory]
    [InlineData("to=2027-03-31", "from", "Вкажіть початок періоду.")]
    [InlineData("from=2027-03-31&to=2027-03-01", "to", "Кінець періоду не може бути раніше за початок.")]
    [InlineData("from=2027-01-01&to=2028-01-02", "to", "Період звіту — не довше 366 днів.")]
    public async Task WrongPeriodGives400(string query, string field, string message)
    {
        var problem = await Problem.ReadAsync(await api.Client.GetAsync($"{Occupancy}?{query}"), HttpStatusCode.BadRequest);

        Assert.Equal([message], problem.Errors![field]);
    }

    [Fact]
    public async Task LeapYearFitsIntoThePeriod()
        => await (await api.Client.GetAsync($"{Occupancy}?hotelId={Seed.Lviv}&from=2028-01-01&to=2028-12-31&groupBy=Month")).AssertStatusAsync(HttpStatusCode.OK);

    [Fact]
    public async Task UnknownHotelGives404()
        => await Problem.ReadAsync(
            await api.Client.GetAsync($"{Occupancy}?hotelId={Guid.NewGuid()}&from=2027-03-01&to=2027-03-02"), HttpStatusCode.NotFound);

    /// <summary>
    /// A hotel of two rooms with a guest checked in today for two nights, the invoice of the nights and a breakfast;
    /// a cancelled prepaid booking that must not count.
    /// </summary>
    private async Task<(TestHotel Hotel, DateOnly Today)> CreateHotelWithStayAsync()
    {
        await using var db = api.CreateDbContext();
        var hotel = await TestData.CreateHotelAsync(db, roomCount: 2);
        var room = hotel.Rooms[0];
        var today = hotel.Today;

        var stay = TestData.NewBooking(hotel, today, nights: 2);
        stay.Confirm(null, DateTime.UtcNow);
        stay.CheckIn(room.Id, room.RoomCategoryId, today, null, DateTime.UtcNow);
        room.Occupy(reservedForThisBooking: false);
        var invoice = new Invoice(stay.Id, null, TestData.Nights(today, 2), DateTime.UtcNow);
        invoice.AddItem(Seed.Breakfast, "Сніданок", today, quantity: 1, 350m, null, DateTime.UtcNow);

        var cancelled = TestData.NewBooking(hotel, today.AddDays(1));
        cancelled.Confirm(null, DateTime.UtcNow);
        var prepaid = new Invoice(cancelled.Id, null, TestData.Nights(today.AddDays(1), 1), DateTime.UtcNow);
        cancelled.Cancel("Змінилися плани", byGuest: false, null, DateTime.UtcNow);

        db.Bookings.AddRange(stay, cancelled);
        db.Invoices.AddRange(invoice, prepaid);
        await db.SaveChangesAsync();
        return (hotel, today);
    }

    private HttpClient ClientWithRoles(Guid hotelId, params string[] roles)
    {
        var client = api.CreateClientForHotel(hotelId);
        client.DefaultRequestHeaders.Remove(TestAuthentication.RolesHeader);
        client.DefaultRequestHeaders.Add(TestAuthentication.RolesHeader, string.Join(",", roles));
        return client;
    }
}
