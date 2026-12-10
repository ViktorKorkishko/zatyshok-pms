using System.Net;
using Microsoft.EntityFrameworkCore;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Billing;
using Zatyshok.Api.Modules.Bookings;
using Zatyshok.Api.Modules.FrontDesk;
using Zatyshok.Api.Modules.Housekeeping;
using Zatyshok.Api.Modules.Reporting;
using Zatyshok.Api.Modules.Rooms;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Rooms;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/front-desk (FR-19 – FR-22, UC-12, UC-13, UC-21): the pre-assignment of a room, check-in with the document
/// check and the upgrade, the invoice opened or synced at check-in, check-out with the cleaning task, the debt that
/// needs the hotel manager, early departure, the dashboard and the hotel scope.
/// </summary>
[Trait("Category", "Integration")]
public class FrontDeskApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/front-desk";

    [Fact]
    public async Task CheckInOccupiesTheRoomAndOpensTheInvoiceWithALinePerNight()
    {
        var hotel = await CreateHotelAsync(rooms: 2);
        var booking = await SaveConfirmedAsync(hotel, hotel.Today, nights: 2);

        var options = await (await api.Client.GetAsync($"{Url}/bookings/{booking.Id}/rooms")).ReadAsync<List<RoomOptionResponse>>();
        var stay = await CheckInAsync(booking.Id, hotel.Rooms[1].Id);
        var invoice = await (await api.Client.GetAsync($"/api/v1/invoices/{stay.Invoice!.Id}")).ReadAsync<InvoiceResponse>();
        var card = await GetBookingAsync(booking.Id);

        Assert.Equal(["101", "102"], options.Select(o => o.Number));
        Assert.All(options, o => Assert.True(o.IsBookedCategory && o.Status == "Free"));
        Assert.Equal(("CheckedIn", hotel.Rooms[1].Id, "102", true), (stay.Status, stay.RoomId, stay.RoomNumber, stay.GuestHasDocument));
        Assert.Equal(("Open", 5000m, 0m, 5000m, false), (stay.Invoice.Status, stay.Invoice.Total, stay.Invoice.Paid, stay.Invoice.Balance, stay.Invoice.IsClosed));
        Assert.Equal([booking.CheckInDate, booking.CheckInDate.AddDays(1)], invoice.Items.Select(i => i.ServiceDate));
        Assert.Equal(RoomStatus.Occupied, (await GetRoomAsync(hotel.Rooms[1].Id)).Status);
        Assert.Contains(card.History, h => h is { EventType: BookingHistoryEventType.StatusChanged, NewValue: "CheckedIn" } && h.AuthorUserId == TestAuthentication.UserId);
    }

    [Fact]
    public async Task CheckInKeepsTheInvoiceOpenedByThePrepayment()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveConfirmedAsync(hotel, hotel.Today, nights: 2);
        var prepaid = await PayAsync(booking.Id, 2500m);

        var stay = await CheckInAsync(booking.Id, hotel.Rooms[0].Id);

        Assert.Equal(prepaid.Id, stay.Invoice!.Id);
        Assert.Equal(("PartiallyPaid", 5000m, 2500m, 2500m), (stay.Invoice.Status, stay.Invoice.Total, stay.Invoice.Paid, stay.Invoice.Balance));
    }

    [Fact]
    public async Task GuestWithoutDocumentIsNotCheckedIn()
    {
        // UC-12 A3: the profile is completed first (FR-23).
        var hotel = await CreateHotelAsync(withDocument: false);
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);

        var card = await (await api.Client.GetAsync($"{Url}/bookings/{booking.Id}")).ReadAsync<StayResponse>();
        var response = await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = hotel.Rooms[0].Id });

        Assert.False(card.GuestHasDocument);
        Assert.StartsWith("Внесіть до профілю гостя тип і номер документа", (await Problem.ReadAsync(response, HttpStatusCode.Conflict)).Detail);
        Assert.Equal(BookingStatus.Confirmed, (await GetBookingAsync(booking.Id)).Status);
        Assert.Equal(RoomStatus.Free, (await GetRoomAsync(hotel.Rooms[0].Id)).Status);
    }

    [Fact]
    public async Task RoomOfAnotherCategoryIsAnUpgradeAtThePriceOfTheBookedOne()
    {
        var hotel = await CreateHotelAsync();
        var superior = await AddCategoryAsync(hotel, "Superior", price: 4000m, roomNumber: "201");
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        await OccupyAsync(hotel.Rooms[0].Id);

        var options = await (await api.Client.GetAsync($"{Url}/bookings/{booking.Id}/rooms")).ReadAsync<List<RoomOptionResponse>>();
        var stay = await CheckInAsync(booking.Id, superior.RoomId, "Немає вільних номерів Standard");
        var card = await GetBookingAsync(booking.Id);

        var option = Assert.Single(options);
        Assert.Equal(("201", false), (option.Number, option.IsBookedCategory));
        Assert.Equal((superior.CategoryId, 2500m, 2500m), (stay.RoomCategoryId, stay.TotalPrice, stay.Invoice!.Total));
        var upgrade = Assert.Single(card.History, h => h.FieldName == nameof(Booking.RoomCategoryId));
        Assert.Equal((hotel.Category.Id.ToString(), superior.CategoryId.ToString(), "Немає вільних номерів Standard"), (upgrade.OldValue, upgrade.NewValue, upgrade.Comment));
    }

    [Fact]
    public async Task UpgradeIsRejectedWhenTheOtherCategoryIsSoldOut()
    {
        // 12.8.2: the stay takes a room of the new category on every night, so its availability is checked.
        var hotel = await CreateHotelAsync();
        var superior = await AddCategoryAsync(hotel, "Superior", price: 4000m, roomNumber: "201");
        await using (var db = api.CreateDbContext())
        {
            var sold = TestData.NewBooking(hotel.Hotel, await db.RoomCategories.FindAsync(superior.CategoryId) ?? throw new InvalidOperationException(), hotel.Guest, hotel.Today, nights: 2);
            sold.Confirm(null, DateTime.UtcNow);
            db.Bookings.Add(sold);
            await db.SaveChangesAsync();
        }

        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        var response = await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = superior.RoomId });

        var card = await GetBookingAsync(booking.Id);

        await Problem.ReadAsync(response, HttpStatusCode.Conflict);
        Assert.Equal((BookingStatus.Confirmed, hotel.Category.Id), (card.Status, card.RoomCategoryId));
        Assert.Equal(RoomStatus.Free, (await GetRoomAsync(superior.RoomId)).Status);
    }

    [Fact]
    public async Task PreAssignedRoomIsReservedUntilTheAssignmentIsRemoved()
    {
        var hotel = await CreateHotelAsync(rooms: 2);
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);

        var assigned = await (await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/assign-room", new { roomId = hotel.Rooms[0].Id })).ReadAsync<StayResponse>();
        var reserved = await GetRoomAsync(hotel.Rooms[0].Id);
        var second = await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/assign-room", new { roomId = hotel.Rooms[1].Id });
        var options = await (await api.Client.GetAsync($"{Url}/bookings/{booking.Id}/rooms")).ReadAsync<List<RoomOptionResponse>>();
        var otherRoom = await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = hotel.Rooms[1].Id });
        var unassigned = await (await api.Client.PostAsync($"{Url}/bookings/{booking.Id}/unassign-room", null)).ReadAsync<StayResponse>();

        Assert.Equal((hotel.Rooms[0].Id, "101"), (assigned.RoomId, assigned.RoomNumber));
        Assert.Equal(RoomStatus.Reserved, reserved.Status);
        Assert.Equal("Бронюванню вже призначено номер; спершу зніміть призначення.", (await Problem.ReadAsync(second, HttpStatusCode.Conflict)).Detail);
        Assert.Equal([("101", "Reserved", true), ("102", "Free", false)], options.Select(o => (o.Number, o.Status, o.IsReservedForThisBooking)));
        Assert.Equal("Бронюванню попередньо призначено інший номер; спершу зніміть призначення.", (await Problem.ReadAsync(otherRoom, HttpStatusCode.Conflict)).Detail);
        Assert.Null(unassigned.RoomId);
        Assert.Equal(RoomStatus.Free, (await GetRoomAsync(hotel.Rooms[0].Id)).Status);
        Assert.Equal(RoomStatus.Free, (await GetRoomAsync(hotel.Rooms[1].Id)).Status);
    }

    [Fact]
    public async Task PreAssignedRoomIsTakenAtCheckIn()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        await (await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/assign-room", new { roomId = hotel.Rooms[0].Id })).AssertStatusAsync(HttpStatusCode.OK);

        var stay = await CheckInAsync(booking.Id, hotel.Rooms[0].Id);

        Assert.Equal(("CheckedIn", hotel.Rooms[0].Id), (stay.Status, stay.RoomId));
        Assert.Equal(RoomStatus.Occupied, (await GetRoomAsync(hotel.Rooms[0].Id)).Status);
    }

    [Fact]
    public async Task CheckOutClosesThePaidInvoiceAndLeavesTheRoomForCleaning()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        await CheckInAsync(booking.Id, hotel.Rooms[0].Id);
        await PayAsync(booking.Id, 2500m);

        // Without a body: no debt to confirm and no early departure.
        var stay = await (await api.Client.PostAsync($"{Url}/bookings/{booking.Id}/check-out", null)).ReadAsync<StayResponse>();
        var tasks = await (await api.Client.GetAsync($"/api/v1/housekeeping-tasks?roomId={hotel.Rooms[0].Id}"))
            .ReadAsync<PagedResponse<HousekeepingTaskResponse>>();
        var serviceAfterClose = await api.Client.PostJsonAsync($"/api/v1/invoices/{stay.Invoice!.Id}/items", new { serviceId = Seed.Breakfast });

        Assert.Equal(("Completed", "Paid", 0m, true), (stay.Status, stay.Invoice.Status, stay.Invoice.Balance, stay.Invoice.IsClosed));
        Assert.Equal(RoomStatus.Dirty, (await GetRoomAsync(hotel.Rooms[0].Id)).Status);
        var task = Assert.Single(tasks.Items);
        Assert.Equal((HousekeepingTaskType.AfterDeparture, HousekeepingTaskStatus.New, booking.Id), (task.Type, task.Status, task.BookingId));
        await Problem.ReadAsync(serviceAfterClose, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task UnpaidBalanceNeedsTheConfirmationOfTheHotelManager()
    {
        // UC-13 A2: the receptionist cannot let a guest with a debt go; the manager can.
        var hotel = await CreateHotelAsync();
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        await CheckInAsync(booking.Id, hotel.Rooms[0].Id);
        var receptionist = ClientWithRoles(hotel.Hotel.Id, RoleCodes.Receptionist);
        var manager = ClientWithRoles(hotel.Hotel.Id, RoleCodes.HotelManager);

        var byReceptionist = await receptionist.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-out", new { confirmDebt = true });
        var unconfirmed = await manager.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-out", new { confirmDebt = false });
        var confirmed = await (await manager.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-out", new { confirmDebt = true })).ReadAsync<StayResponse>();

        Assert.StartsWith("За рахунком залишилося сплатити 2500.00 грн.", (await Problem.ReadAsync(byReceptionist, HttpStatusCode.Conflict)).Detail);
        await Problem.ReadAsync(unconfirmed, HttpStatusCode.Conflict);
        Assert.Equal(("Completed", 2500m, true), (confirmed.Status, confirmed.Invoice!.Balance, confirmed.Invoice.IsClosed));
        Assert.Equal(RoomStatus.Dirty, (await GetRoomAsync(hotel.Rooms[0].Id)).Status);
    }

    [Fact]
    public async Task EarlyDepartureLeavesOnlyTheStayedNightsAndTheOverpaymentIsRefunded()
    {
        // UC-13 A1: the guest arrived yesterday for three nights, paid them all and leaves today.
        var hotel = await CreateHotelAsync();
        var today = hotel.Today;
        var booking = await SaveConfirmedAsync(hotel, today.AddDays(-1), nights: 3);
        await PayAsync(booking.Id, 7500m);
        await CheckInAsync(booking.Id, hotel.Rooms[0].Id);

        var stay = await (await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-out", new { })).ReadAsync<StayResponse>();
        var refunded = await (await api.Client.PostJsonAsync("/api/v1/payments", new { bookingId = booking.Id, kind = "Refund", method = "Card", amount = 5000m }))
            .ReadAsync<InvoiceResponse>(HttpStatusCode.Created);

        Assert.Equal(("Completed", today, 2500m), (stay.Status, stay.CheckOutDate, stay.TotalPrice));
        Assert.Equal((2500m, 7500m, -5000m), (stay.Invoice!.Total, stay.Invoice.Paid, stay.Invoice.Balance));
        Assert.Equal([today.AddDays(-1)], refunded.Items.Select(i => i.ServiceDate));
        Assert.Equal((InvoiceStatus.Paid, 0m), (refunded.Status, refunded.Balance));
    }

    [Fact]
    public async Task DepartureOnTheArrivalDayLeavesTheFirstNightOnly()
    {
        // UC-13 A1 on the arrival day: the first night is paid, the others leave the invoice, the booking and the
        // occupancy, so the report and the availability agree.
        var hotel = await CreateHotelAsync();
        var today = hotel.Today;
        var booking = await SaveConfirmedAsync(hotel, today, nights: 3);
        await PayAsync(booking.Id, 7500m);
        await CheckInAsync(booking.Id, hotel.Rooms[0].Id);

        var stay = await (await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-out", new { })).ReadAsync<StayResponse>();
        var report = await (await api.Client.GetAsync($"/api/v1/reports/occupancy?hotelId={hotel.Hotel.Id}&from={today:yyyy-MM-dd}&to={today.AddDays(2):yyyy-MM-dd}"))
            .ReadAsync<OccupancyReportResponse>();

        Assert.Equal(("Completed", today.AddDays(1), 2500m), (stay.Status, stay.CheckOutDate, stay.TotalPrice));
        Assert.Equal((2500m, 7500m, -5000m), (stay.Invoice!.Total, stay.Invoice.Paid, stay.Invoice.Balance));
        Assert.Equal([1, 0, 0], report.Periods.Select(p => p.Figures.OccupiedRoomNights));
    }

    [Fact]
    public async Task OneNightStayLeftOnTheArrivalDayKeepsItsNight()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        await CheckInAsync(booking.Id, hotel.Rooms[0].Id);
        await PayAsync(booking.Id, 2500m);

        var stay = await (await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-out", new { })).ReadAsync<StayResponse>();

        Assert.Equal((hotel.Today.AddDays(1), 2500m, 0m), (stay.CheckOutDate, stay.Invoice!.Total, stay.Invoice.Balance));
    }

    [Fact]
    public async Task EarlyDepartureMayKeepTheUnusedNights()
    {
        var hotel = await CreateHotelAsync();
        var today = hotel.Today;
        var booking = await SaveConfirmedAsync(hotel, today.AddDays(-1), nights: 3);
        await PayAsync(booking.Id, 7500m);
        await CheckInAsync(booking.Id, hotel.Rooms[0].Id);

        var stay = await (await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-out", new { keepUnusedNights = true })).ReadAsync<StayResponse>();

        Assert.Equal((today.AddDays(2), 7500m, 0m), (stay.CheckOutDate, stay.Invoice!.Total, stay.Invoice.Balance));
    }

    [Fact]
    public async Task DashboardShowsTodaysArrivalsDeparturesGuestsAndRooms()
    {
        var hotel = await CreateHotelAsync(rooms: 4);
        var today = hotel.Today;
        var arrival = await SaveConfirmedAsync(hotel, today);
        var inHouse = await SaveConfirmedAsync(hotel, today, nights: 2);
        await CheckInAsync(inHouse.Id, hotel.Rooms[2].Id);
        var departure = await SaveCheckedInAsync(hotel, hotel.Rooms[1], today.AddDays(-2), nights: 2);
        await SaveConfirmedAsync(hotel, today.AddDays(1));

        var dashboard = await (await api.Client.GetAsync($"{Url}/dashboard?hotelId={hotel.Hotel.Id}")).ReadAsync<FrontDeskDashboardResponse>();
        var ownHotel = await (await api.CreateClientForHotel(hotel.Hotel.Id).GetAsync($"{Url}/dashboard")).ReadAsync<FrontDeskDashboardResponse>();
        var withoutHotel = await api.Client.GetAsync($"{Url}/dashboard");
        var otherHotel = await api.CreateClientForHotel(Seed.Kyiv).GetAsync($"{Url}/dashboard?hotelId={hotel.Hotel.Id}");

        Assert.Equal((hotel.Hotel.Id, today), (dashboard.HotelId, dashboard.Today));
        Assert.Equal([arrival.Id], dashboard.Arrivals.Select(s => s.BookingId));
        Assert.Equal([departure.Id], dashboard.Departures.Select(s => s.BookingId));
        Assert.Equal([departure.Id, inHouse.Id], dashboard.InHouse.Select(s => s.BookingId));
        Assert.Equal(
            new Dictionary<string, int> { ["Free"] = 2, ["Reserved"] = 0, ["Occupied"] = 2, ["Dirty"] = 0, ["OutOfOrder"] = 0 },
            dashboard.RoomsByStatus);
        Assert.Equal(dashboard.InHouse.Select(s => s.BookingId), ownHotel.InHouse.Select(s => s.BookingId));
        Assert.Contains("hotelId", (await Problem.ReadAsync(withoutHotel, HttpStatusCode.BadRequest)).Errors!.Keys);
        await Problem.ReadAsync(otherHotel, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DashboardTellsWhetherACleanRoomWaitsForEachArrival()
    {
        // UC-21: the pre-assigned room waits for its guest; the other arrivals share the free rooms of the category,
        // and a dirty room is not ready yet.
        var hotel = await CreateHotelAsync(rooms: 4);
        var today = hotel.Today;
        var assigned = await SaveConfirmedAsync(hotel, today);
        var first = await SaveConfirmedAsync(hotel, today);
        var second = await SaveConfirmedAsync(hotel, today);
        var inHouse = await SaveCheckedInAsync(hotel, hotel.Rooms[3], today.AddDays(-1), nights: 2);
        await (await api.Client.PostJsonAsync($"{Url}/bookings/{assigned.Id}/assign-room", new { roomId = hotel.Rooms[0].Id })).AssertStatusAsync(HttpStatusCode.OK);
        await using (var db = api.CreateDbContext())
        {
            var dirty = await db.Rooms.SingleAsync(r => r.Id == hotel.Rooms[2].Id);
            dirty.Occupy(reservedForThisBooking: false);
            dirty.MarkDirty();
            await db.SaveChangesAsync();
        }

        var dashboard = await (await api.Client.GetAsync($"{Url}/dashboard?hotelId={hotel.Hotel.Id}")).ReadAsync<FrontDeskDashboardResponse>();

        var ready = dashboard.Arrivals.ToDictionary(s => s.BookingId, s => s.HasReadyRoom);
        Assert.Equal(3, ready.Count);
        Assert.True(ready[assigned.Id]);
        Assert.Equal([false, true], new[] { ready[first.Id], ready[second.Id] }.Order());
        Assert.Null(Assert.Single(dashboard.InHouse, s => s.BookingId == inHouse.Id).HasReadyRoom);

        // The free room is taken: no clean room is left for the other arrival.
        var checkedIn = ready[first.Id] == true ? first : second;
        await CheckInAsync(checkedIn.Id, hotel.Rooms[1].Id);
        var later = await (await api.Client.GetAsync($"{Url}/dashboard?hotelId={hotel.Hotel.Id}")).ReadAsync<FrontDeskDashboardResponse>();
        Assert.False(Assert.Single(later.Arrivals, s => s.BookingId != assigned.Id).HasReadyRoom);
    }

    [Fact]
    public async Task UserOfAnotherHotelDoesNotFindTheBookingAndARoomOfAnotherHotelIsNotFound()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        var kyiv = api.CreateClientForHotel(Seed.Kyiv);

        await Problem.ReadAsync(await kyiv.GetAsync($"{Url}/bookings/{booking.Id}"), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await kyiv.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = hotel.Rooms[0].Id }), HttpStatusCode.NotFound);
        var foreignRoom = await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = Seed.KyivRoom101 });
        Assert.Equal("Номер не знайдено в готелі бронювання.", (await Problem.ReadAsync(foreignRoom, HttpStatusCode.NotFound)).Detail);
    }

    [Fact]
    public async Task CheckInBeforeTheArrivalDayAndRepeatedCheckInAreRejected()
    {
        var hotel = await CreateHotelAsync(rooms: 2);
        var future = await SaveConfirmedAsync(hotel, hotel.Today.AddDays(1));
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        await CheckInAsync(booking.Id, hotel.Rooms[0].Id);

        var early = await api.Client.PostJsonAsync($"{Url}/bookings/{future.Id}/check-in", new { roomId = hotel.Rooms[1].Id });
        var again = await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = hotel.Rooms[1].Id });
        var emptyRoom = await api.Client.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { });

        Assert.Equal("Заселення можливе не раніше дати заїзду.", (await Problem.ReadAsync(early, HttpStatusCode.Conflict)).Detail);
        await Problem.ReadAsync(again, HttpStatusCode.Conflict);
        Assert.Contains("roomId", (await Problem.ReadAsync(emptyRoom, HttpStatusCode.BadRequest)).Errors!.Keys);
        Assert.Equal(RoomStatus.Free, (await GetRoomAsync(hotel.Rooms[1].Id)).Status);
    }

    [Fact]
    public async Task OnlyTheReceptionistChecksInAndAHousekeeperHasNoAccess()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveConfirmedAsync(hotel, hotel.Today);
        var housekeeper = ClientWithRoles(hotel.Hotel.Id, RoleCodes.Housekeeper);

        await Problem.ReadAsync(await housekeeper.GetAsync($"{Url}/bookings/{booking.Id}"), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await housekeeper.PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = hotel.Rooms[0].Id }), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await ClientWithRoles(hotel.Hotel.Id, RoleCodes.HotelManager).PostJsonAsync($"{Url}/bookings/{booking.Id}/check-in", new { roomId = hotel.Rooms[0].Id }), HttpStatusCode.Forbidden);
    }

    private HttpClient ClientWithRoles(Guid hotelId, params string[] roles)
    {
        var client = api.CreateClientForHotel(hotelId);
        client.DefaultRequestHeaders.Remove(TestAuthentication.RolesHeader);
        client.DefaultRequestHeaders.Add(TestAuthentication.RolesHeader, string.Join(",", roles));
        return client;
    }

    private async Task<StayResponse> CheckInAsync(Guid bookingId, Guid roomId, string? comment = null)
        => await (await api.Client.PostJsonAsync($"{Url}/bookings/{bookingId}/check-in", new { roomId, comment })).ReadAsync<StayResponse>();

    private async Task<InvoiceResponse> PayAsync(Guid bookingId, decimal amount)
        => await (await api.Client.PostJsonAsync("/api/v1/payments", new { bookingId, method = "Card", amount })).ReadAsync<InvoiceResponse>(HttpStatusCode.Created);

    private async Task<BookingResponse> GetBookingAsync(Guid id)
        => await (await api.Client.GetAsync($"/api/v1/bookings/{id}")).ReadAsync<BookingResponse>();

    private async Task<RoomResponse> GetRoomAsync(Guid id)
        => await (await api.Client.GetAsync($"/api/v1/rooms/{id}")).ReadAsync<RoomResponse>();

    // A hotel whose guest has the document data of check-in (FR-23), unless said otherwise.
    private async Task<TestHotel> CreateHotelAsync(int rooms = 1, bool withDocument = true)
    {
        await using var db = api.CreateDbContext();
        var hotel = await TestData.CreateHotelAsync(db, rooms);
        if (withDocument)
        {
            hotel.Guest.DocumentType = DocumentType.Passport;
            hotel.Guest.DocumentNumber = "МК123456";
            await db.SaveChangesAsync();
        }

        return hotel;
    }

    // A Confirmed booking saved through the domain model: the API does not accept a check-in date in the past.
    private async Task<Booking> SaveConfirmedAsync(TestHotel hotel, DateOnly checkIn, int nights = 1)
    {
        await using var db = api.CreateDbContext();
        var booking = TestData.NewBooking(hotel, checkIn, nights);
        booking.Confirm(null, DateTime.UtcNow);
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking;
    }

    // A guest checked in on an earlier day, with the room occupied and the invoice opened as the front desk does it.
    private async Task<Booking> SaveCheckedInAsync(TestHotel hotel, Room room, DateOnly checkIn, int nights)
    {
        await using var db = api.CreateDbContext();
        var booking = TestData.NewBooking(hotel, checkIn, nights);
        booking.Confirm(null, DateTime.UtcNow);
        booking.CheckIn(room.Id, room.RoomCategoryId, checkIn, null, DateTime.UtcNow);
        db.Bookings.Add(booking);
        db.Invoices.Add(new Invoice(booking.Id, null, TestData.Nights(checkIn, nights), DateTime.UtcNow));
        var tracked = await db.Rooms.FindAsync(room.Id) ?? throw new InvalidOperationException();
        tracked.Occupy(reservedForThisBooking: false);
        await db.SaveChangesAsync();
        return booking;
    }

    private async Task OccupyAsync(Guid roomId)
    {
        await using var db = api.CreateDbContext();
        var room = await db.Rooms.FindAsync(roomId) ?? throw new InvalidOperationException();
        room.Occupy(reservedForThisBooking: false);
        await db.SaveChangesAsync();
    }

    private async Task<(Guid CategoryId, Guid RoomId)> AddCategoryAsync(TestHotel hotel, string name, decimal price, string roomNumber)
    {
        await using var db = api.CreateDbContext();
        var category = TestData.NewCategory(name);
        var room = TestData.NewRoom(hotel.Hotel, category, roomNumber);
        db.RoomCategories.Add(category);
        db.Rates.Add(new Rate { HotelId = hotel.Hotel.Id, RoomCategoryId = category.Id, BasePricePerNight = price });
        db.Rooms.Add(room);
        await db.SaveChangesAsync();
        return (category.Id, room.Id);
    }
}
