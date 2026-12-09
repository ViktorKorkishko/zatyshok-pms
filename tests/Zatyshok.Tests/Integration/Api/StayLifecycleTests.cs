using System.Net;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Billing;
using Zatyshok.Api.Modules.Bookings;
using Zatyshok.Api.Modules.FrontDesk;
using Zatyshok.Api.Modules.Housekeeping;
using Zatyshok.Api.Modules.Rooms;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Rooms;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// The whole stay of a guest through the API, each step by the role that does it (figure 8.3): the booking, the
/// prepayment, check-in, a service, the final payment, check-out, the cleaning after departure and the room ready for
/// the next guest.
/// </summary>
[Trait("Category", "Integration")]
public class StayLifecycleTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string HousekeeperPassword = "Pokojivka2026!";

    [Fact]
    public async Task GuestStaysFromTheBookingToTheCleanedRoom()
    {
        var hotel = await CreateHotelAsync();
        var today = hotel.Today;
        var room = hotel.Rooms[0];
        var agent = ClientWithRoles(hotel.Hotel.Id, RoleCodes.ReservationAgent);
        var receptionist = ClientWithRoles(hotel.Hotel.Id, RoleCodes.Receptionist);
        var accountant = ClientWithRoles(hotel.Hotel.Id, RoleCodes.Accountant);
        var headHousekeeper = ClientWithRoles(hotel.Hotel.Id, RoleCodes.HeadHousekeeper);
        Guid housekeeperId;
        string housekeeperEmail;
        await using (var db = api.CreateDbContext())
        {
            var user = await TestData.CreateHotelStaffAsync(db, RoleCodes.Housekeeper, hotel.Hotel.Id, "Мельник Оксана Петрівна", HousekeeperPassword);
            (housekeeperId, housekeeperEmail) = (user.Id, user.Email);
        }

        // 1. The reservation agent books two nights from today; the guest has confirmed.
        var booking = await (await agent.PostJsonAsync("/api/v1/bookings", new
        {
            hotelId = hotel.Hotel.Id,
            roomCategoryId = hotel.Category.Id,
            guestId = hotel.Guest.Id,
            checkIn = today,
            checkOut = today.AddDays(2),
            guestsCount = 1,
            source = "Phone",
            confirmedByGuest = true,
        })).ReadAsync<BookingResponse>(HttpStatusCode.Created);
        Assert.Equal((BookingStatus.Confirmed, 5000m), (booking.Status, booking.TotalPrice));

        // 2. The accountant records the prepayment of the first night: it opens the invoice.
        var prepaid = await (await accountant.PostJsonAsync("/api/v1/payments", new { bookingId = booking.Id, method = "BankTransfer", amount = 2500m }))
            .ReadAsync<InvoiceResponse>(HttpStatusCode.Created);
        Assert.Equal((InvoiceStatus.PartiallyPaid, 2500m), (prepaid.Status, prepaid.Balance));

        // 3. The receptionist sees the arrival and checks the guest in.
        var arrivals = await (await receptionist.GetAsync("/api/v1/front-desk/dashboard")).ReadAsync<FrontDeskDashboardResponse>();
        Assert.Equal(booking.Id, Assert.Single(arrivals.Arrivals).BookingId);
        var stay = await (await receptionist.PostJsonAsync($"/api/v1/front-desk/bookings/{booking.Id}/check-in", new { roomId = room.Id }))
            .ReadAsync<StayResponse>();
        Assert.Equal(("CheckedIn", prepaid.Id, 2500m), (stay.Status, stay.Invoice!.Id, stay.Invoice.Balance));

        // 4. Breakfast for two goes to the invoice.
        var withService = await (await receptionist.PostJsonAsync($"/api/v1/invoices/{prepaid.Id}/items", new { serviceId = Seed.Breakfast, quantity = 2, unitPrice = 250m }))
            .ReadAsync<InvoiceResponse>(HttpStatusCode.Created);
        Assert.Equal((5500m, 3000m), (withService.Total, withService.Balance));

        // 5. On departure the guest pays the rest by card and is checked out.
        var paid = await (await receptionist.PostJsonAsync("/api/v1/payments", new { bookingId = booking.Id, method = "Card", amount = 3000m }))
            .ReadAsync<InvoiceResponse>(HttpStatusCode.Created);
        Assert.Equal(InvoiceStatus.Paid, paid.Status);
        var completed = await (await receptionist.PostAsync($"/api/v1/front-desk/bookings/{booking.Id}/check-out", null)).ReadAsync<StayResponse>();
        Assert.Equal(("Completed", true), (completed.Status, completed.Invoice!.IsClosed));
        Assert.Equal(RoomStatus.Dirty, (await RoomAsync(room.Id)).Status);

        // 6. The head housekeeper gives the cleaning after departure to the housekeeper, who does it.
        var tasks = await (await headHousekeeper.GetAsync($"/api/v1/housekeeping-tasks?roomId={room.Id}"))
            .ReadAsync<PagedResponse<HousekeepingTaskResponse>>();
        var task = Assert.Single(tasks.Items);
        Assert.Equal((HousekeepingTaskType.AfterDeparture, booking.Id), (task.Type, task.BookingId));
        await (await headHousekeeper.PostJsonAsync($"/api/v1/housekeeping-tasks/{task.Id}/assign", new { assignedToUserId = housekeeperId }))
            .AssertStatusAsync(HttpStatusCode.OK);
        var housekeeper = await api.SignInAsync(housekeeperEmail, HousekeeperPassword);
        await (await housekeeper.PostAsync($"/api/v1/housekeeping-tasks/{task.Id}/start", null)).AssertStatusAsync(HttpStatusCode.OK);
        var done = await (await housekeeper.PostAsync($"/api/v1/housekeeping-tasks/{task.Id}/complete", null)).ReadAsync<HousekeepingTaskResponse>();
        Assert.Equal(HousekeepingTaskStatus.Done, done.Status);

        // 7. The room is free for the next guest; the booking keeps the whole story.
        Assert.Equal(RoomStatus.Free, (await RoomAsync(room.Id)).Status);
        var card = await (await api.Client.GetAsync($"/api/v1/bookings/{booking.Id}")).ReadAsync<BookingResponse>();
        Assert.Equal(
            ["Confirmed", "CheckedIn", "Completed"],
            card.History.Where(h => h.EventType == BookingHistoryEventType.StatusChanged).Select(h => h.NewValue));
        Assert.Equal(["2500.00", "3000.00"], card.History.Where(h => h.EventType == BookingHistoryEventType.PaymentRecorded).Select(h => h.NewValue));
    }

    private HttpClient ClientWithRoles(Guid hotelId, params string[] roles)
    {
        var client = api.CreateClientForHotel(hotelId);
        client.DefaultRequestHeaders.Remove(TestAuthentication.RolesHeader);
        client.DefaultRequestHeaders.Add(TestAuthentication.RolesHeader, string.Join(",", roles));
        return client;
    }

    private async Task<RoomResponse> RoomAsync(Guid id)
        => await (await api.Client.GetAsync($"/api/v1/rooms/{id}")).ReadAsync<RoomResponse>();

    private async Task<TestHotel> CreateHotelAsync()
    {
        await using var db = api.CreateDbContext();
        var hotel = await TestData.CreateHotelAsync(db);
        hotel.Guest.DocumentType = DocumentType.IdCard;
        hotel.Guest.DocumentNumber = "000123456";
        await db.SaveChangesAsync();
        return hotel;
    }
}
