using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Audit;
using Zatyshok.Api.Modules.Housekeeping;
using Zatyshok.Api.Modules.Rooms;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Rooms;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/housekeeping-tasks (FR-27 – FR-29, UC-14, UC-15, UC-23): planning and assignment by the head housekeeper,
/// the housekeeper's own tasks, the room that becomes free after the cleaning, a fault found during the work.
/// </summary>
[Trait("Category", "Integration")]
public class HousekeepingTasksApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/housekeeping-tasks";
    private const string Password = "Pokojivka2026!";

    [Fact]
    public async Task AssignedCleaningDoneByTheHousekeeperMakesTheRoomFree()
    {
        var hotel = await CreateHotelAsync();
        var room = hotel.Rooms[0];
        await ChangeRoomAsync(room.Id, r => { r.Occupy(reservedForThisBooking: false); r.MarkDirty(); });
        var housekeeper = await CreateHousekeeperAsync(hotel, "Ткачук Ірина Василівна");

        var response = await api.Client.PostJsonAsync(Url, new { roomId = room.Id, type = "Routine", priority = 1, notes = "Гість просить до 12:00." });
        var created = await response.ReadAsync<HousekeepingTaskResponse>(HttpStatusCode.Created);
        var housekeepers = await (await api.Client.GetAsync($"{Url}/housekeepers?hotelId={hotel.Hotel.Id}")).ReadAsync<List<HousekeeperResponse>>();
        var assigned = await (await api.Client.PostJsonAsync($"{Url}/{created.Id}/assign", new { assignedToUserId = housekeeper.Id })).ReadAsync<HousekeepingTaskResponse>();

        Assert.Equal($"{Url}/{created.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(
            (hotel.Hotel.Id, room.Number, HousekeepingTaskType.Routine, HousekeepingTaskStatus.New, (short)1, TestAuthentication.UserId),
            (created.HotelId, created.RoomNumber, created.Type, created.Status, created.Priority, created.CreatedByUserId));
        Assert.Equal(housekeeper.Id, Assert.Single(housekeepers).Id);
        Assert.Equal((HousekeepingTaskStatus.Assigned, "Ткачук Ірина Василівна"), (assigned.Status, assigned.AssigneeName));

        var client = await api.SignInAsync(housekeeper.Email, Password);
        var mine = await (await client.GetAsync(Url)).ReadAsync<PagedResponse<HousekeepingTaskResponse>>();
        var started = await (await client.PostAsync($"{Url}/{created.Id}/start", null)).ReadAsync<HousekeepingTaskResponse>();
        var done = await (await client.PostAsync($"{Url}/{created.Id}/complete", null)).ReadAsync<HousekeepingTaskResponse>();

        Assert.Equal(created.Id, Assert.Single(mine.Items).Id);
        Assert.Equal(HousekeepingTaskStatus.InProgress, started.Status);
        Assert.NotNull(started.StartedAtUtc);
        Assert.Equal(HousekeepingTaskStatus.Done, done.Status);
        Assert.NotNull(done.CompletedAtUtc);
        Assert.Equal(RoomStatus.Free, (await RoomAsync(room.Id)).Status);
    }

    [Fact]
    public async Task HousekeeperSeesAndDoesOnlyHerOwnTasks()
    {
        var hotel = await CreateHotelAsync(roomCount: 2);
        var first = await CreateHousekeeperAsync(hotel, "Перша Покоївка");
        var second = await CreateHousekeeperAsync(hotel, "Друга Покоївка");
        var own = await CreateAssignedAsync(hotel.Rooms[0].Id, first.Id);
        var foreign = await CreateAssignedAsync(hotel.Rooms[1].Id, second.Id);
        var unassigned = await CreateAsync(hotel.Rooms[1].Id);

        var client = await api.SignInAsync(first.Email, Password);
        var mine = await (await client.GetAsync($"{Url}?pageSize=100")).ReadAsync<PagedResponse<HousekeepingTaskResponse>>();
        var foreignCard = await client.GetAsync($"{Url}/{foreign.Id}");
        var foreignStart = await client.PostAsync($"{Url}/{foreign.Id}/start", null);
        var unassignedStart = await client.PostAsync($"{Url}/{unassigned.Id}/start", null);
        var filtered = await (await client.GetAsync($"{Url}?assignedToUserId={second.Id}")).ReadAsync<PagedResponse<HousekeepingTaskResponse>>();

        Assert.Equal(own.Id, Assert.Single(mine.Items).Id);
        await Problem.ReadAsync(foreignCard, HttpStatusCode.NotFound);
        await Problem.ReadAsync(foreignStart, HttpStatusCode.NotFound);
        await Problem.ReadAsync(unassignedStart, HttpStatusCode.NotFound);
        Assert.Empty(filtered.Items);
    }

    [Fact]
    public async Task HousekeeperDoesNotPlanOrAssignTasks()
    {
        var hotel = await CreateHotelAsync();
        var housekeeper = await CreateHousekeeperAsync(hotel, "Покоївка Без Прав");
        var task = await CreateAssignedAsync(hotel.Rooms[0].Id, housekeeper.Id);
        var client = await api.SignInAsync(housekeeper.Email, Password);

        await Problem.ReadAsync(await client.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, type = "Deep" }), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await client.PostJsonAsync($"{Url}/{task.Id}/assign", new { assignedToUserId = housekeeper.Id }), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await client.PostAsync($"{Url}/{task.Id}/cancel", null), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TaskIsAssignedOnlyToAHousekeeperOfTheRoomsHotel()
    {
        var hotel = await CreateHotelAsync();
        var otherHotel = await CreateHotelAsync();
        var stranger = await CreateHousekeeperAsync(otherHotel, "Покоївка Іншого Готелю");
        var task = await CreateAsync(hotel.Rooms[0].Id);

        var toStranger = await api.Client.PostJsonAsync($"{Url}/{task.Id}/assign", new { assignedToUserId = stranger.Id });
        var toAgent = await api.Client.PostJsonAsync($"{Url}/{task.Id}/assign", new { assignedToUserId = TestAuthentication.UserId });

        const string expected = "Оберіть покоївку готелю цього номера з діючим обліковим записом.";
        Assert.Equal(expected, Assert.Single((await Problem.ReadAsync(toStranger, HttpStatusCode.BadRequest)).Errors!["assignedToUserId"]));
        Assert.Equal(expected, Assert.Single((await Problem.ReadAsync(toAgent, HttpStatusCode.BadRequest)).Errors!["assignedToUserId"]));
        Assert.Equal(HousekeepingTaskStatus.New, (await GetAsync(task.Id)).Status);
    }

    [Fact]
    public async Task ReassignmentIsWrittenToTheAuditLog()
    {
        // UC-15 A1: the head housekeeper reassigns a task; the log keeps both assignees and the hotel of the room.
        var hotel = await CreateHotelAsync();
        var first = await CreateHousekeeperAsync(hotel, "Перша Покоївка");
        var second = await CreateHousekeeperAsync(hotel, "Друга Покоївка");
        var task = await CreateAssignedAsync(hotel.Rooms[0].Id, first.Id);

        var reassigned = await (await api.Client.PostJsonAsync($"{Url}/{task.Id}/assign", new { assignedToUserId = second.Id })).ReadAsync<HousekeepingTaskResponse>();
        var entries = (await (await api.Client.GetAsync($"/api/v1/audit-logs?entityType=HousekeepingTask&entityId={task.Id}"))
            .ReadAsync<PagedResponse<AuditLogResponse>>()).Items;

        Assert.Equal((HousekeepingTaskStatus.Assigned, second.Id), (reassigned.Status, reassigned.AssignedToUserId));
        Assert.Equal(["Update", "StatusChange", "Create"], entries.Select(e => e.Action.ToString()));
        Assert.All(entries, e => Assert.Equal(hotel.Hotel.Id, e.HotelId));
        var assignee = entries[0].Changes!.Value.GetProperty("AssignedToUserId").EnumerateArray().Select(v => v.GetString()).ToList();
        Assert.Equal([first.Id.ToString(), second.Id.ToString()], assignee);
    }

    [Fact]
    public async Task StartedTaskIsReassignedAndFinishedByTheNewHousekeeper()
    {
        // UC-15 A1: a task in progress goes to another housekeeper; it stays in progress and only she finishes it.
        var hotel = await CreateHotelAsync();
        var first = await CreateHousekeeperAsync(hotel, "Захворіла Покоївка");
        var second = await CreateHousekeeperAsync(hotel, "Підмінна Покоївка");
        var task = await CreateAssignedAsync(hotel.Rooms[0].Id, first.Id);
        var firstClient = await api.SignInAsync(first.Email, Password);
        await (await firstClient.PostAsync($"{Url}/{task.Id}/start", null)).AssertStatusAsync(HttpStatusCode.OK);

        var reassigned = await (await api.Client.PostJsonAsync($"{Url}/{task.Id}/assign", new { assignedToUserId = second.Id })).ReadAsync<HousekeepingTaskResponse>();
        var byFirst = await firstClient.PostAsync($"{Url}/{task.Id}/complete", null);
        var secondClient = await api.SignInAsync(second.Email, Password);
        var done = await (await secondClient.PostAsync($"{Url}/{task.Id}/complete", null)).ReadAsync<HousekeepingTaskResponse>();

        Assert.Equal((HousekeepingTaskStatus.InProgress, second.Id), (reassigned.Status, reassigned.AssignedToUserId));
        Assert.Equal(HttpStatusCode.NotFound, byFirst.StatusCode); // the task left her list (FR-28)
        Assert.Equal(HousekeepingTaskStatus.Done, done.Status);
    }

    [Fact]
    public async Task OnlyRoutineAndDeepCleaningsArePlannedByHand()
    {
        var hotel = await CreateHotelAsync();

        var response = await api.Client.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, type = "AfterDeparture", priority = 4 });

        var problem = await Problem.ReadAsync(response, HttpStatusCode.BadRequest);
        Assert.StartsWith("Вручну створюються поточні (Routine) і генеральні (Deep) прибирання", Assert.Single(problem.Errors!["type"]));
        Assert.Equal("Пріоритет — від 1 (високий) до 3 (низький).", Assert.Single(problem.Errors!["priority"]));
    }

    [Fact]
    public async Task DoneTaskIsNotCancelled()
    {
        var hotel = await CreateHotelAsync();
        var housekeeper = await CreateHousekeeperAsync(hotel, "Сумлінна Покоївка");
        var task = await CreateAssignedAsync(hotel.Rooms[0].Id, housekeeper.Id);
        var client = await api.SignInAsync(housekeeper.Email, Password);
        await (await client.PostAsync($"{Url}/{task.Id}/start", null)).AssertStatusAsync(HttpStatusCode.OK);
        await (await client.PostAsync($"{Url}/{task.Id}/complete", null)).AssertStatusAsync(HttpStatusCode.OK);

        var problem = await Problem.ReadAsync(await api.Client.PostAsync($"{Url}/{task.Id}/cancel", null), HttpStatusCode.Conflict);

        Assert.Equal("Завдання на прибирання: дію «скасувати» заборонено в стані «виконано».", problem.Detail);
    }

    [Fact]
    public async Task FaultFoundDuringTheCleaningKeepsTheRoomOutOfOrder()
    {
        // UC-14 A1: the housekeeper registers the fault before finishing; the done task does not free the room.
        var hotel = await CreateHotelAsync();
        var room = hotel.Rooms[0];
        await ChangeRoomAsync(room.Id, r => { r.Occupy(reservedForThisBooking: false); r.MarkDirty(); });
        var housekeeper = await CreateHousekeeperAsync(hotel, "Уважна Покоївка");
        var task = await CreateAssignedAsync(room.Id, housekeeper.Id);
        var client = await api.SignInAsync(housekeeper.Email, Password);
        await (await client.PostAsync($"{Url}/{task.Id}/start", null)).AssertStatusAsync(HttpStatusCode.OK);

        var fault = await (await client.PostJsonAsync("/api/v1/maintenance-issues", new { roomId = room.Id, description = "Тріснула раковина.", housekeepingTaskId = task.Id }))
            .ReadAsync<MaintenanceIssueResponse>(HttpStatusCode.Created);
        var done = await (await client.PostAsync($"{Url}/{task.Id}/complete", null)).ReadAsync<HousekeepingTaskResponse>();

        Assert.Equal((task.Id, housekeeper.Id, "Уважна Покоївка"), (fault.HousekeepingTaskId, fault.ReportedByUserId, fault.ReportedByName));
        Assert.Equal(HousekeepingTaskStatus.Done, done.Status);
        Assert.Equal(RoomStatus.OutOfOrder, (await RoomAsync(room.Id)).Status);
    }

    [Fact]
    public async Task UserOfOneHotelSeesOnlyItsTasks()
    {
        var hotel = await CreateHotelAsync();
        var task = await CreateAsync(hotel.Rooms[0].Id);
        var kyivOnly = api.CreateClientForHotel(Seed.Kyiv);

        await Problem.ReadAsync(await kyivOnly.GetAsync($"{Url}/{task.Id}"), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await kyivOnly.GetAsync($"{Url}?hotelId={hotel.Hotel.Id}"), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await kyivOnly.GetAsync($"{Url}/housekeepers?hotelId={hotel.Hotel.Id}"), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await kyivOnly.PostJsonAsync(Url, new { roomId = hotel.Rooms[0].Id, type = "Deep" }), HttpStatusCode.NotFound);
        var own = await (await kyivOnly.GetAsync($"{Url}?pageSize=100")).ReadAsync<PagedResponse<HousekeepingTaskResponse>>();
        Assert.All(own.Items, t => Assert.Equal(Seed.Kyiv, t.HotelId));
    }

    [Fact]
    public async Task HousekeepersOfTheNetworkNeedAHotel()
    {
        var problem = await Problem.ReadAsync(await api.Client.GetAsync($"{Url}/housekeepers"), HttpStatusCode.BadRequest);

        Assert.Equal("Вкажіть готель.", Assert.Single(problem.Errors!["hotelId"]));
    }

    [Fact]
    public async Task FrontDeskHurriesTheOpenCleaningOfARoomAndTheHousekeeperSeesItFirst()
    {
        // UC-12 A1: the guest waits for a dirty room; its open tasks go first in the list of the housekeeper (UC-23).
        var hotel = await CreateHotelAsync(roomCount: 2);
        var housekeeper = await CreateHousekeeperAsync(hotel, "Швидка Покоївка");
        var other = await CreateAssignedAsync(hotel.Rooms[1].Id, housekeeper.Id);
        var waited = await CreateAssignedAsync(hotel.Rooms[0].Id, housekeeper.Id);
        var receptionist = await CreateStaffAsync(hotel, RoleCodes.Receptionist, "Уважна Адміністраторка");
        var client = await api.SignInAsync(receptionist.Email, Password);

        var urgent = await (await client.PostJsonAsync($"{Url}/urgent", new { roomId = hotel.Rooms[0].Id })).ReadAsync<List<HousekeepingTaskResponse>>();
        var maid = await api.SignInAsync(housekeeper.Email, Password);
        var mine = await (await maid.GetAsync(Url)).ReadAsync<PagedResponse<HousekeepingTaskResponse>>();

        var task = Assert.Single(urgent);
        Assert.Equal((waited.Id, (short)1, HousekeepingTaskStatus.Assigned), (task.Id, task.Priority, task.Status));
        Assert.Equal([waited.Id, other.Id], mine.Items.Select(t => t.Id));
        Assert.Equal((short)2, (await GetAsync(other.Id)).Priority);
    }

    [Fact]
    public async Task RoomWithoutAnOpenTaskIsNotHurried()
    {
        var hotel = await CreateHotelAsync();
        var done = await CreateAsync(hotel.Rooms[0].Id);
        await (await api.Client.PostAsync($"{Url}/{done.Id}/cancel", null)).AssertStatusAsync(HttpStatusCode.OK);

        var response = await api.Client.PostJsonAsync($"{Url}/urgent", new { roomId = hotel.Rooms[0].Id });
        var empty = await api.Client.PostJsonAsync($"{Url}/urgent", new { roomId = Guid.Empty });

        Assert.Equal("Для номера 101 немає відкритого завдання на прибирання.", (await Problem.ReadAsync(response, HttpStatusCode.Conflict)).Detail);
        Assert.Equal("Оберіть номер.", Assert.Single((await Problem.ReadAsync(empty, HttpStatusCode.BadRequest)).Errors!["roomId"]));
    }

    [Fact]
    public async Task OnlyTheFrontDeskAndTheManagersOfTheHotelHurryACleaning()
    {
        var hotel = await CreateHotelAsync();
        var housekeeper = await CreateHousekeeperAsync(hotel, "Покоївка Без Поспіху");
        await CreateAssignedAsync(hotel.Rooms[0].Id, housekeeper.Id);
        var maid = await api.SignInAsync(housekeeper.Email, Password);
        var kyivOnly = api.CreateClientForHotel(Seed.Kyiv);

        await Problem.ReadAsync(await maid.PostJsonAsync($"{Url}/urgent", new { roomId = hotel.Rooms[0].Id }), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await kyivOnly.PostJsonAsync($"{Url}/urgent", new { roomId = hotel.Rooms[0].Id }), HttpStatusCode.NotFound);
    }

    private async Task<HousekeepingTaskResponse> CreateAsync(Guid roomId)
        => await (await api.Client.PostJsonAsync(Url, new { roomId, type = "Routine" })).ReadAsync<HousekeepingTaskResponse>(HttpStatusCode.Created);

    private async Task<HousekeepingTaskResponse> CreateAssignedAsync(Guid roomId, Guid housekeeperId)
    {
        var task = await CreateAsync(roomId);
        return await (await api.Client.PostJsonAsync($"{Url}/{task.Id}/assign", new { assignedToUserId = housekeeperId })).ReadAsync<HousekeepingTaskResponse>();
    }

    private async Task<HousekeepingTaskResponse> GetAsync(Guid id)
        => await (await api.Client.GetAsync($"{Url}/{id}")).ReadAsync<HousekeepingTaskResponse>();

    private async Task<RoomResponse> RoomAsync(Guid roomId)
        => await (await api.Client.GetAsync($"/api/v1/rooms/{roomId}")).ReadAsync<RoomResponse>();

    private Task<User> CreateHousekeeperAsync(TestHotel hotel, string fullName)
        => CreateStaffAsync(hotel, RoleCodes.Housekeeper, fullName);

    private async Task<User> CreateStaffAsync(TestHotel hotel, string roleCode, string fullName)
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelStaffAsync(db, roleCode, hotel.Hotel.Id, fullName, Password);
    }

    private async Task<TestHotel> CreateHotelAsync(int roomCount = 1)
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelAsync(db, roomCount);
    }

    private async Task ChangeRoomAsync(Guid roomId, Action<Room> change)
    {
        await using var db = api.CreateDbContext();
        change(await db.Rooms.SingleAsync(r => r.Id == roomId));
        await db.SaveChangesAsync();
    }
}
