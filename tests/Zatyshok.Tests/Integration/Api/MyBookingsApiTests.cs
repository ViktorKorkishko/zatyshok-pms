using System.Net;
using Microsoft.EntityFrameworkCore;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Bookings;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/me/bookings (FR-11, FR-14, FR-15, FR-17, FR-18): the guest books on the portal and the booking is confirmed
/// at once, changes and cancels the own bookings, cancels only before the deadline and never reaches another guest's
/// booking. Every test has a guest account of its own with a linked profile, as after the registration (UC-01).
/// </summary>
[Trait("Category", "Integration")]
public class MyBookingsApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/me/bookings";
    private const string Password = "Тестовий-пароль-1";
    private static readonly PasswordHasher Hasher = new();

    [Fact]
    public async Task BookingOfTheGuestIsConfirmedAtOnceWithBothHistoryRecordsAndTheLetter()
    {
        var hotel = await CreateHotelAsync();
        var (client, userId, guestId, email) = await SignedInGuestAsync();
        var checkIn = hotel.Today.AddDays(10);

        var response = await client.PostJsonAsync(Url, Body(hotel, checkIn, nights: 2, wishes: "Високий поверх"));
        var booking = await response.ReadAsync<BookingResponse>(HttpStatusCode.Created);

        Assert.Equal($"{Url}/{booking.Id}", response.Headers.Location?.AbsolutePath);
        Assert.Equal((BookingStatus.Confirmed, BookingSource.Portal, guestId, 5000m, "Високий поверх"),
            (booking.Status, booking.Source, booking.GuestId, booking.TotalPrice, booking.Wishes));
        Assert.Equal([BookingHistoryEventType.Created, BookingHistoryEventType.StatusChanged], booking.History.Select(h => h.EventType));
        Assert.All(booking.History, h => Assert.Equal(userId, h.AuthorUserId));
        await using var db = api.CreateDbContext();
        var letter = await db.OutboxMessages.SingleAsync(m => m.RelatedEntityId == booking.Id);
        Assert.Equal(("BookingConfirmed", email), (letter.Type, letter.Recipient));
    }

    [Fact]
    public async Task HistoryNamesTheGuestForTheStaffAndHidesTheNameOfTheEmployeeFromTheGuest()
    {
        var hotel = await CreateHotelAsync();
        var (client, _, _, _) = await SignedInGuestAsync();
        var booking = await (await client.PostJsonAsync(Url, Body(hotel, hotel.Today.AddDays(12)))).ReadAsync<BookingResponse>(HttpStatusCode.Created);
        await (await api.Client.PostJsonAsync($"/api/v1/bookings/{booking.Id}/cancel", new { reason = "Гість зателефонував" })).AssertStatusAsync(HttpStatusCode.OK);

        var forStaff = await (await api.Client.GetAsync($"/api/v1/bookings/{booking.Id}")).ReadAsync<BookingResponse>();
        var forGuest = await (await client.GetAsync($"{Url}/{booking.Id}")).ReadAsync<BookingResponse>();

        Assert.Equal(["гість", "гість", "Шевчук Андрій Іванович"], forStaff.History.Select(h => h.AuthorName));
        Assert.Equal(["гість", "гість", "працівник готелю"], forGuest.History.Select(h => h.AuthorName));
    }

    [Fact]
    public async Task GuestSeesAndTouchesOnlyTheOwnBookings()
    {
        var hotel = await CreateHotelAsync(roomCount: 2);
        var (mine, _, _, _) = await SignedInGuestAsync();
        var (other, _, _, _) = await SignedInGuestAsync();
        var own = await (await mine.PostJsonAsync(Url, Body(hotel, hotel.Today.AddDays(20)))).ReadAsync<BookingResponse>(HttpStatusCode.Created);
        var foreign = await (await other.PostJsonAsync(Url, Body(hotel, hotel.Today.AddDays(21)))).ReadAsync<BookingResponse>(HttpStatusCode.Created);

        var list = await (await mine.GetAsync(Url)).ReadAsync<PagedResponse<BookingSummaryResponse>>();

        Assert.Equal([own.Id], list.Items.Select(b => b.Id));
        await (await mine.GetAsync($"{Url}/{own.Id}")).AssertStatusAsync(HttpStatusCode.OK);
        await Problem.ReadAsync(await mine.GetAsync($"{Url}/{foreign.Id}"), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await mine.GetAsync($"{Url}/{Seed.ConfirmedLvivBooking}"), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await mine.PutJsonAsync($"{Url}/{foreign.Id}", Change(hotel, hotel.Today.AddDays(22), 1)), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await mine.PostAsync($"{Url}/{foreign.Id}/cancel", null), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await mine.GetAsync($"/api/v1/bookings/{own.Id}"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GuestChangesTheDatesAndThePriceFollows()
    {
        var hotel = await CreateHotelAsync();
        var (client, _, _, _) = await SignedInGuestAsync();
        var booking = await (await client.PostJsonAsync(Url, Body(hotel, hotel.Today.AddDays(30)))).ReadAsync<BookingResponse>(HttpStatusCode.Created);

        var changed = await (await client.PutJsonAsync($"{Url}/{booking.Id}", Change(hotel, hotel.Today.AddDays(30), nights: 3)))
            .ReadAsync<BookingResponse>();

        Assert.Equal((3, 7500m), (changed.NightCount, changed.TotalPrice));
        Assert.Contains(changed.History, h => h.FieldName == "CheckOutDate");
    }

    [Fact]
    public async Task GuestCancelsBeforeTheDeadlineWithoutAReason()
    {
        var hotel = await CreateHotelAsync();
        var (client, _, _, email) = await SignedInGuestAsync();
        var booking = await (await client.PostJsonAsync(Url, Body(hotel, hotel.Today.AddDays(15)))).ReadAsync<BookingResponse>(HttpStatusCode.Created);

        var cancelled = await (await client.PostAsync($"{Url}/{booking.Id}/cancel", null)).ReadAsync<BookingResponse>();
        var again = await Problem.ReadAsync(await client.PostAsync($"{Url}/{booking.Id}/cancel", null), HttpStatusCode.Conflict);

        Assert.Equal((BookingStatus.Cancelled, null), (cancelled.Status, cancelled.CancellationReason));
        Assert.Contains("заборонено", again.Detail);
        await using var db = api.CreateDbContext();
        var letter = await db.OutboxMessages.SingleAsync(m => m.RelatedEntityId == booking.Id && m.Type == "BookingCancelled");
        Assert.Equal(email, letter.Recipient);
        Assert.Contains("скасовано за вашим запитом", letter.Body);
    }

    [Fact]
    public async Task AfterTheDeadlineTheGuestIsSentToTheHotel()
    {
        var hotel = await CreateHotelAsync();
        await using (var db = api.CreateDbContext())
        {
            var saved = await db.Hotels.SingleAsync(h => h.Id == hotel.Hotel.Id);
            saved.Phone = "+380441112233";
            await db.SaveChangesAsync();
        }

        var (client, _, _, _) = await SignedInGuestAsync();

        // A check-in today: the deadline, 18:00 of the day before, has passed already.
        var booking = await (await client.PostJsonAsync(Url, Body(hotel, hotel.Today))).ReadAsync<BookingResponse>(HttpStatusCode.Created);
        var problem = await Problem.ReadAsync(await client.PostAsync($"{Url}/{booking.Id}/cancel", null), HttpStatusCode.Conflict);

        Assert.StartsWith("Граничний термін безкоштовного скасування минув (18:00 ", problem.Detail);
        Assert.EndsWith($"Скасувати бронювання можна лише через готель «{hotel.Hotel.Name}»: +380441112233.", problem.Detail);
        Assert.Equal(BookingStatus.Confirmed, (await (await client.GetAsync($"{Url}/{booking.Id}")).ReadAsync<BookingResponse>()).Status);
    }

    [Fact]
    public async Task NoFreeRoomGivesConflictAndOnlyGuestsUseTheseEndpoints()
    {
        var hotel = await CreateHotelAsync();
        var (first, _, _, _) = await SignedInGuestAsync();
        var (second, _, _, _) = await SignedInGuestAsync();
        var checkIn = hotel.Today.AddDays(40);
        await (await first.PostJsonAsync(Url, Body(hotel, checkIn))).AssertStatusAsync(HttpStatusCode.Created);

        var full = await Problem.ReadAsync(await second.PostJsonAsync(Url, Body(hotel, checkIn)), HttpStatusCode.Conflict);
        var staff = await api.SignInAsync("receptionist@zatyshok.ua");

        Assert.StartsWith($"У готелі «{hotel.Hotel.Name}» немає вільних номерів", full.Detail);
        await Problem.ReadAsync(await staff.GetAsync(Url), HttpStatusCode.Forbidden);
    }

    private static object Body(TestHotel hotel, DateOnly checkIn, int nights = 1, string? wishes = null) => new
    {
        hotelId = hotel.Hotel.Id,
        roomCategoryId = hotel.Category.Id,
        checkIn,
        checkOut = checkIn.AddDays(nights),
        guestsCount = 1,
        wishes,
    };

    private static object Change(TestHotel hotel, DateOnly checkIn, int nights)
        => new { checkIn, checkOut = checkIn.AddDays(nights), roomCategoryId = hotel.Category.Id, guestsCount = 1 };

    // A confirmed guest account with its profile, as UC-01 leaves it, signed in with a real token.
    private async Task<(HttpClient Client, Guid UserId, Guid GuestId, string Email)> SignedInGuestAsync()
    {
        var email = $"guest.{TestData.Unique()}@example.com";
        await using (var db = api.CreateDbContext())
        {
            var roleId = await db.Roles.Where(r => r.Code == RoleCodes.Guest).Select(r => r.Id).SingleAsync();
            var user = User.RegisterGuest(email, Hasher.Hash(Password), roleId, DateTime.UtcNow);
            user.ConfirmEmail();
            var guest = new Guest { UserId = user.Id, LastName = "Гончар", FirstName = "Олег", Email = email, PersonalDataConsentAtUtc = DateTime.UtcNow };
            db.Users.Add(user);
            db.Guests.Add(guest);
            await db.SaveChangesAsync();
            return (await api.SignInAsync(email, Password), user.Id, guest.Id, email);
        }
    }

    private async Task<TestHotel> CreateHotelAsync(int roomCount = 1)
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelAsync(db, roomCount);
    }
}
