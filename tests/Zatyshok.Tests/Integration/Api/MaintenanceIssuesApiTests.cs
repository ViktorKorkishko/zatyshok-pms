using System.Data;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Housekeeping;
using Zatyshok.Api.Modules.Rooms;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Rooms;
using Zatyshok.Infrastructure.Modules.Notifications;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/maintenance-issues (FR-30, UC-16): a fault puts a room out of order under the rate lock, its resolution
/// returns the room to service with a deep cleaning; an occupied room is not put out of order (UC-16 A1); a room needed
/// for bookings already made warns the managers of the hotel (UC-16 A2).
/// </summary>
[Trait("Category", "Integration")]
public class MaintenanceIssuesApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/maintenance-issues";

    [Fact]
    public async Task FaultPutsTheRoomOutOfOrderAndItsResolutionReturnsTheRoomWithADeepCleaning()
    {
        var hotel = await CreateHotelAsync();
        var room = hotel.Rooms[0];

        var response = await api.Client.PostJsonAsync(Url, new { roomId = room.Id, description = "  Протікає змішувач у ванній. " });
        var issue = await response.ReadAsync<MaintenanceIssueResponse>(HttpStatusCode.Created);
        var outOfOrder = await RoomAsync(room.Id);
        var open = await ListAsync($"hotelId={hotel.Hotel.Id}&isOpen=true");

        Assert.Equal($"{Url}/{issue.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(
            (hotel.Hotel.Id, room.Number, "Протікає змішувач у ванній.", TestAuthentication.UserId, "Шевчук Андрій Іванович", true),
            (issue.HotelId, issue.RoomNumber, issue.Description, issue.ReportedByUserId, issue.ReportedByName, issue.IsOpen));
        Assert.Equal(RoomStatus.OutOfOrder, outOfOrder.Status);
        Assert.Equal(issue.Id, Assert.Single(open.Items).Id);

        var resolved = await (await api.Client.PostJsonAsync($"{Url}/{issue.Id}/resolve", new { resolutionNote = "Замінено картридж." }))
            .ReadAsync<MaintenanceIssueResponse>();
        var task = Assert.Single((await TasksAsync(hotel)).Items);

        Assert.Equal((false, TestAuthentication.UserId, "Замінено картридж."), (resolved.IsOpen, resolved.ResolvedByUserId, resolved.ResolutionNote));
        Assert.NotNull(resolved.ResolvedAtUtc);
        Assert.Equal(RoomStatus.Dirty, (await RoomAsync(room.Id)).Status);
        Assert.Equal(
            (room.Id, HousekeepingTaskType.Deep, HousekeepingTaskStatus.New, (Guid?)null, "Після усунення несправності: Протікає змішувач у ванній."),
            (task.RoomId, task.Type, task.Status, task.CreatedByUserId, task.Notes));
        Assert.Empty((await ListAsync($"hotelId={hotel.Hotel.Id}&isOpen=true")).Items);
    }

    [Fact]
    public async Task FaultThatLeavesBookingsWithoutARoomWarnsTheManagersOfTheHotel()
    {
        var hotel = await CreateHotelAsync(roomCount: 2);
        var today = hotel.Today;
        await using (var db = api.CreateDbContext())
        {
            // Nights from today: +1 has one booking, +2 has two — as many as there are rooms.
            foreach (var (checkIn, nights) in new[] { (today.AddDays(1), 2), (today.AddDays(2), 1) })
            {
                var booking = TestData.NewBooking(hotel, checkIn, nights);
                booking.Confirm(null, DateTime.UtcNow);
                db.Bookings.Add(booking);
            }

            await db.SaveChangesAsync();
        }

        var manager = await CreateStaffAsync(hotel.Hotel.Id, RoleCodes.HotelManager, "Мельник Олена Петрівна");
        var blockedManager = await CreateStaffAsync(hotel.Hotel.Id, RoleCodes.HotelManager, "Заблокований Менеджер", block: true);
        var housekeeper = await CreateStaffAsync(hotel.Hotel.Id, RoleCodes.Housekeeper, "Бондар Галина Степанівна");

        var issue = await RegisterAsync(hotel.Rooms[0].Id);

        var night = Assert.Single(issue.Shortage);
        Assert.Equal((today.AddDays(2), 1, 2), (night.Night, night.Rooms, night.Bookings));
        Assert.Empty((await GetAsync(issue.Id)).Shortage);

        await using var check = api.CreateDbContext();
        var letter = Assert.Single(await check.OutboxMessages.Where(m => m.RelatedEntityId == issue.Id).ToListAsync());
        Assert.Equal((LetterTypes.RoomShortage, manager.Email, LetterTypes.MaintenanceIssueEntity), (letter.Type, letter.Recipient, letter.RelatedEntityType));
        Assert.NotEqual(blockedManager.Email, letter.Recipient);
        Assert.NotEqual(housekeeper.Email, letter.Recipient);
        Assert.Contains("Доброго дня, Мельник Олена Петрівна!", letter.Body);
        Assert.Contains($"Номер {hotel.Rooms[0].Number} (категорія «{hotel.Category.Name}»)", letter.Body);
        Assert.Contains($"- з {today.AddDays(2):dd.MM.yyyy} на {today.AddDays(3):dd.MM.yyyy}: бронювань 2, номерів 1", letter.Body);
        Assert.Contains("Не працює кондиціонер.", letter.Body);
        Assert.Contains("/maintenance", letter.Body);
    }

    [Fact]
    public async Task FaultThatLeavesEveryBookingARoomWarnsNobody()
    {
        var hotel = await CreateHotelAsync(roomCount: 2);
        await using (var db = api.CreateDbContext())
        {
            var booking = TestData.NewBooking(hotel, hotel.Today.AddDays(1), 2);
            booking.Confirm(null, DateTime.UtcNow);
            db.Bookings.Add(booking);
            await db.SaveChangesAsync();
        }

        await CreateStaffAsync(hotel.Hotel.Id, RoleCodes.HotelManager, "Мельник Олена Петрівна");

        var issue = await RegisterAsync(hotel.Rooms[0].Id);

        Assert.Empty(issue.Shortage);
        await using var check = api.CreateDbContext();
        Assert.False(await check.OutboxMessages.AnyAsync(m => m.RelatedEntityId == issue.Id));
    }

    [Fact]
    public async Task FaultIsResolvedOnlyOnce()
    {
        var hotel = await CreateHotelAsync();
        var issue = await RegisterAsync(hotel.Rooms[0].Id);
        await (await api.Client.PostJsonAsync($"{Url}/{issue.Id}/resolve", new { })).AssertStatusAsync(HttpStatusCode.OK);

        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync($"{Url}/{issue.Id}/resolve", new { }), HttpStatusCode.Conflict);

        Assert.Equal("Несправність уже усунуто.", problem.Detail);
        Assert.Single((await TasksAsync(hotel)).Items);
    }

    [Fact]
    public async Task OccupiedRoomIsNotPutOutOfOrder()
    {
        var hotel = await CreateHotelAsync();
        var room = hotel.Rooms[0];
        await ChangeRoomAsync(room.Id, r => r.Occupy(reservedForThisBooking: false));

        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync(Url, new { roomId = room.Id, description = "Не працює телевізор." }), HttpStatusCode.Conflict);

        Assert.StartsWith("Несправність у зайнятому номері записується в примітки", problem.Detail);
        Assert.Equal(RoomStatus.Occupied, (await RoomAsync(room.Id)).Status);
        Assert.Empty((await ListAsync($"roomId={room.Id}")).Items);
    }

    [Fact]
    public async Task RoomOutOfOrderGetsNoSecondFault()
    {
        var hotel = await CreateHotelAsync();
        await RegisterAsync(hotel.Rooms[0].Id);

        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, description = "Ще одна." }), HttpStatusCode.Conflict);

        Assert.Equal("Номер: дію «вивести з експлуатації» заборонено в стані «на ремонті».", problem.Detail);
    }

    [Fact]
    public async Task TaskOfAnotherRoomGivesValidationProblem()
    {
        var hotel = await CreateHotelAsync();

        var response = await api.Client.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, description = "Розбите дзеркало.", housekeepingTaskId = Guid.NewGuid() });

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("Завдання на прибирання цього номера не знайдено.", Assert.Single(problem.Errors!["housekeepingTaskId"]));
        Assert.Equal(RoomStatus.Free, (await RoomAsync(hotel.Rooms[0].Id)).Status);
    }

    [Fact]
    public async Task EmptyDescriptionGivesValidationProblem()
    {
        var hotel = await CreateHotelAsync();

        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, description = "" }), HttpStatusCode.BadRequest);

        Assert.Equal("Опишіть несправність.", Assert.Single(problem.Errors!["description"]));
    }

    [Fact]
    public async Task RegistrationWaitsForTheRateLockOfItsCategory()
    {
        // 12.8.2: a booking of the pair holds the rate row; putting a room of the pair out of order must wait until
        // the booking's transaction ends, so the booking counts the rooms correctly.
        var hotel = await CreateHotelAsync();
        await using var booking = api.CreateDbContext();
        await using var transaction = await booking.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await booking.Database.ExecuteSqlAsync($"""SELECT 1 FROM rooms."Rates" WHERE "Id" = {hotel.Rate.Id} FOR UPDATE""");

        var request = api.Client.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, description = "Не зачиняється вікно." });
        await RowLocks.WaitUntilSomeSessionWaitsForLockAsync(api);

        Assert.False(request.IsCompleted);
        await transaction.CommitAsync();
        await (await request).AssertStatusAsync(HttpStatusCode.Created);
        Assert.Equal(RoomStatus.OutOfOrder, (await RoomAsync(hotel.Rooms[0].Id)).Status);
    }

    [Fact]
    public async Task UserOfOneHotelSeesOnlyItsFaults()
    {
        var hotel = await CreateHotelAsync();
        var issue = await RegisterAsync(hotel.Rooms[0].Id);
        var kyivOnly = api.CreateClientForHotel(Seed.Kyiv);

        var foreignIssue = await kyivOnly.GetAsync($"{Url}/{issue.Id}");
        var foreignFilter = await kyivOnly.GetAsync($"{Url}?hotelId={hotel.Hotel.Id}");
        var foreignRoom = await kyivOnly.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, description = "Чужий номер." });
        var foreignResolve = await kyivOnly.PostJsonAsync($"{Url}/{issue.Id}/resolve", new { });
        var own = await (await kyivOnly.GetAsync($"{Url}?pageSize=100")).ReadAsync<PagedResponse<MaintenanceIssueResponse>>();

        await Problem.ReadAsync(foreignIssue, HttpStatusCode.NotFound);
        await Problem.ReadAsync(foreignFilter, HttpStatusCode.Forbidden);
        Assert.Equal("Номер не знайдено.", (await Problem.ReadAsync(foreignRoom, HttpStatusCode.NotFound)).Detail);
        await Problem.ReadAsync(foreignResolve, HttpStatusCode.NotFound);
        Assert.All(own.Items, i => Assert.Equal(Seed.Kyiv, i.HotelId));
        Assert.True((await GetAsync(issue.Id)).IsOpen);
    }

    [Fact]
    public async Task ReceptionistHasNoAccess()
    {
        var receptionist = await api.SignInAsync("receptionist@zatyshok.ua");

        await Problem.ReadAsync(await receptionist.GetAsync(Url), HttpStatusCode.Forbidden);
    }

    private async Task<MaintenanceIssueResponse> RegisterAsync(Guid roomId)
        => await (await api.Client.PostJsonAsync(Url, new { roomId, description = "Не працює кондиціонер." })).ReadAsync<MaintenanceIssueResponse>(HttpStatusCode.Created);

    private async Task<MaintenanceIssueResponse> GetAsync(Guid id)
        => await (await api.Client.GetAsync($"{Url}/{id}")).ReadAsync<MaintenanceIssueResponse>();

    private async Task<PagedResponse<MaintenanceIssueResponse>> ListAsync(string query)
        => await (await api.Client.GetAsync($"{Url}?{query}")).ReadAsync<PagedResponse<MaintenanceIssueResponse>>();

    private async Task<PagedResponse<HousekeepingTaskResponse>> TasksAsync(TestHotel hotel)
        => await (await api.Client.GetAsync($"/api/v1/housekeeping-tasks?hotelId={hotel.Hotel.Id}")).ReadAsync<PagedResponse<HousekeepingTaskResponse>>();

    private async Task<RoomResponse> RoomAsync(Guid roomId)
        => await (await api.Client.GetAsync($"/api/v1/rooms/{roomId}")).ReadAsync<RoomResponse>();

    private async Task<TestHotel> CreateHotelAsync(int roomCount = 1)
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelAsync(db, roomCount);
    }

    private async Task<Domain.Modules.Identity.User> CreateStaffAsync(Guid hotelId, string roleCode, string fullName, bool block = false)
    {
        await using var db = api.CreateDbContext();
        var user = await TestData.CreateHotelStaffAsync(db, roleCode, hotelId, fullName, "!test");
        if (block)
        {
            user.Block();
            await db.SaveChangesAsync();
        }

        return user;
    }

    private async Task ChangeRoomAsync(Guid roomId, Action<Room> change)
    {
        await using var db = api.CreateDbContext();
        change(await db.Rooms.SingleAsync(r => r.Id == roomId));
        await db.SaveChangesAsync();
    }
}
