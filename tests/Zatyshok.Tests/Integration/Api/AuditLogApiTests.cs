using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Audit;
using Zatyshok.Api.Modules.Bookings;
using Zatyshok.Api.Modules.Identity;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity.Contracts;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// The audit log (FR-04, UC-19, NFR-09): entries of the audited entities written with the change itself, with old
/// and new values, masked personal values and no password hash, and the view of the log in the hotel scope.
/// </summary>
[Trait("Category", "Integration")]
public class AuditLogApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/audit-logs";

    [Fact]
    public async Task RoomStatusChangeNamesTheAuthorTheRequestAndBothValues()
    {
        var hotel = await CreateHotelAsync();
        var room = hotel.Rooms[0];
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/maintenance-issues")
        {
            Content = JsonContent.Create(new { roomId = room.Id, description = "Не працює кондиціонер." }),
            Headers = { { "X-Correlation-Id", "audit-room-1" } },
        };
        await (await api.Client.SendAsync(request)).AssertStatusAsync(HttpStatusCode.Created);

        var entry = Assert.Single(await ListAsync($"entityType=Room&entityId={room.Id}"));

        Assert.Equal(
            (AuditAction.StatusChange, TestAuthentication.UserId, "Тестовий Користувач", hotel.Hotel.Id, "audit-room-1"),
            (entry.Action, entry.UserId, entry.UserName, entry.HotelId, entry.CorrelationId));
        Assert.Equal(["Free", "OutOfOrder"], Values(entry, "Status"));
        Assert.Single(entry.Changes!.Value.EnumerateObject());
    }

    [Fact]
    public async Task BookingWishesAreMaskedAndTheOtherValuesKept()
    {
        var hotel = await CreateHotelAsync();
        var checkIn = hotel.Today.AddDays(5);
        var booking = await (await api.Client.PostJsonAsync("/api/v1/bookings", new
        {
            hotelId = hotel.Hotel.Id,
            roomCategoryId = hotel.Category.Id,
            guestId = hotel.Guest.Id,
            checkIn,
            checkOut = checkIn.AddDays(2),
            guestsCount = 1,
            source = "Phone",
            wishes = "Номер біля ліфта, алергія на пір'я",
        })).ReadAsync<BookingResponse>(HttpStatusCode.Created);
        await (await api.Client.PostAsync($"/api/v1/bookings/{booking.Id}/confirm", null)).AssertStatusAsync(HttpStatusCode.OK);

        var entries = await ListAsync($"entityType=Booking&entityId={booking.Id}");

        Assert.Equal([AuditAction.StatusChange, AuditAction.Create], entries.Select(e => e.Action));
        var created = entries[1];
        Assert.Equal([null, "***"], Values(created, "Wishes"));
        Assert.Equal([null, "New"], Values(created, "Status"));
        Assert.Equal(5000m, created.Changes!.Value.GetProperty("TotalPrice")[1].GetDecimal());
        Assert.Equal(checkIn.ToString("yyyy-MM-dd"), created.Changes!.Value.GetProperty("CheckInDate")[1].GetString());
        Assert.DoesNotContain("ліфта", created.Changes!.Value.GetRawText());
        Assert.Equal(["New", "Confirmed"], Values(entries[0], "Status"));
        Assert.Equal(hotel.Hotel.Id, entries[0].HotelId);
    }

    [Fact]
    public async Task AccountEntriesHideTheEmailAndNeverHoldThePasswordHash()
    {
        var email = $"staff.{TestData.Unique()}@zatyshok.ua";
        var account = await (await api.Client.PostJsonAsync("/api/v1/users", new { email, fullName = "Тестова Особа", role = RoleCodes.Accountant }))
            .ReadAsync<StaffAccountResponse>(HttpStatusCode.Created);
        await (await api.Client.PostAsync($"/api/v1/users/{account.Id}/block", null)).AssertStatusAsync(HttpStatusCode.OK);

        var entries = await ListAsync($"entityType=User&entityId={account.Id}");

        Assert.Equal([AuditAction.StatusChange, AuditAction.Create], entries.Select(e => e.Action));
        var created = entries[1].Changes!.Value;
        Assert.Equal([null, "***"], Values(entries[1], "Email"));
        Assert.Equal("Тестова Особа", created.GetProperty("FullName")[1].GetString());
        Assert.True(created.GetProperty("MustChangePassword")[1].GetBoolean());
        Assert.False(created.TryGetProperty("PasswordHash", out _));
        Assert.DoesNotContain(email, created.GetRawText());
        Assert.DoesNotContain("$argon2id$", created.GetRawText());
        Assert.Equal(["Active", "Blocked"], Values(entries[0], "Status"));
    }

    [Fact]
    public async Task LoginCountersGiveNoUpdateEntryOnlyTheLogin()
    {
        await api.SignInAsync("manager@zatyshok.ua");
        var managerId = Infrastructure.Persistence.DevelopmentDataSeeder.UserId(6);

        var entries = await ListAsync($"entityType=User&entityId={managerId}");

        Assert.NotEmpty(entries);
        Assert.DoesNotContain(entries, e => e.Action == AuditAction.Update);
        Assert.Contains(entries, e => e.Action == AuditAction.Login);
    }

    [Fact]
    public async Task HotelManagerSeesOnlyTheOwnHotelAndTheOtherRolesNothing()
    {
        var manager = await api.SignInAsync("manager@zatyshok.ua");
        var admin = await api.SignInAsync("admin@zatyshok.ua");
        var receptionist = await api.SignInAsync("receptionist@zatyshok.ua");

        var own = await (await manager.GetAsync($"{Url}?pageSize=100")).ReadAsync<PagedResponse<AuditLogResponse>>();
        var lviv = await (await admin.GetAsync($"{Url}?hotelId={Seed.Lviv}&pageSize=100")).ReadAsync<PagedResponse<AuditLogResponse>>();

        Assert.NotEmpty(own.Items);
        Assert.All(own.Items, e => Assert.Equal(Seed.Kyiv, e.HotelId));
        Assert.NotEmpty(lviv.Items);
        Assert.All(lviv.Items, e => Assert.Equal(Seed.Lviv, e.HotelId));
        await Problem.ReadAsync(await manager.GetAsync($"{Url}?hotelId={Seed.Lviv}"), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await receptionist.GetAsync(Url), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PeriodFiltersTheEntriesAndMustNotBeReversed()
    {
        var future = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var past = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");

        var none = await (await api.Client.GetAsync($"{Url}?from={future}")).ReadAsync<PagedResponse<AuditLogResponse>>();
        var recent = await (await api.Client.GetAsync($"{Url}?from={past}&to={future}")).ReadAsync<PagedResponse<AuditLogResponse>>();
        var reversed = await Problem.ReadAsync(await api.Client.GetAsync($"{Url}?from={future}&to={past}"), HttpStatusCode.BadRequest);

        Assert.Empty(none.Items);
        Assert.NotEmpty(recent.Items);
        Assert.Equal(["Кінець періоду має бути пізніше за початок."], reversed.Errors!["to"]);
    }

    private async Task<List<AuditLogResponse>> ListAsync(string query)
        => (await (await api.Client.GetAsync($"{Url}?{query}")).ReadAsync<PagedResponse<AuditLogResponse>>()).Items.ToList();

    private static IEnumerable<string?> Values(AuditLogResponse entry, string field)
        => entry.Changes!.Value.GetProperty(field).EnumerateArray()
            .Select(v => v.ValueKind == JsonValueKind.Null ? null : v.ToString())
            .ToList();

    private async Task<TestHotel> CreateHotelAsync()
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelAsync(db);
    }
}
