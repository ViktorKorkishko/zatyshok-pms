using System.Data.Common;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Bookings;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Infrastructure;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/bookings (FR-12 – FR-18, UC-05 – UC-07): creation under the rate lock, the life cycle, changes with
/// the recalculated cost, the history, the list and the hotel scope. Each test books in a hotel of its own.
/// </summary>
[Trait("Category", "Integration")]
public class BookingsApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/bookings";

    [Fact]
    public async Task OperatorBookingConfirmedByTheGuestIsConfirmedAtOnce()
    {
        var hotel = await CreateHotelAsync();
        var checkIn = hotel.Today.AddDays(10);

        var response = await api.Client.PostJsonAsync(Url, NewBooking(hotel, checkIn, nights: 2, confirmedByGuest: true, wishes: " Тихий номер "));

        var booking = await response.ReadAsync<BookingResponse>(HttpStatusCode.Created);
        Assert.Equal($"{Url}/{booking.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.True(booking.Number >= 100001);
        Assert.Equal((checkIn, checkIn.AddDays(2), 2, 1), (booking.CheckInDate, booking.CheckOutDate, booking.NightCount, booking.GuestsCount));
        Assert.Equal(2 * TestData.Price, booking.TotalPrice);
        Assert.Equal([TestData.Price, TestData.Price], booking.Nights.Select(n => n.Price));
        Assert.Equal("Тихий номер", booking.Wishes);
        Assert.Equal(BookingSource.Phone, booking.Source);
        Assert.Equal((hotel.Hotel.Name, hotel.Category.Name, "Петренко Іван"), (booking.HotelName, booking.RoomCategoryName, booking.GuestName));

        // FR-15: 18:00 Kyiv time on the day before check-in.
        Assert.Equal(hotel.Hotel.GetFreeCancellationUntilUtc(checkIn), booking.FreeCancellationUntilUtc);

        // UC-04, step 6: both events in the history, in order, by the signed-in operator (FR-17).
        Assert.Equal(
            [(BookingHistoryEventType.Created, null, null), (BookingHistoryEventType.StatusChanged, "New", "Confirmed")],
            booking.History.Select(h => (h.EventType, h.OldValue, h.NewValue)));
        Assert.All(booking.History, h => Assert.Equal(TestAuthentication.UserId, h.AuthorUserId));
    }

    [Fact]
    public async Task HistoryNamesTheEmployeeAndTheSystem()
    {
        // UC-17, step 3: who made each change, in words.
        var hotel = await CreateHotelAsync();
        var created = await CreateAsync(NewBooking(hotel, hotel.Today.AddDays(10), confirmedByGuest: false));
        await using (var db = api.CreateDbContext())
        {
            var saved = await db.Bookings.Include(b => b.History).SingleAsync(b => b.Id == created.Id);
            saved.Confirm(null, DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        var booking = await GetAsync(created.Id);

        Assert.Equal(
            [(BookingHistoryEventType.Created, "Шевчук Андрій Іванович"), (BookingHistoryEventType.StatusChanged, "система")],
            booking.History.Select(h => (h.EventType, h.AuthorName)));
    }

    [Fact]
    public async Task NewBookingHoldsNoRoomUntilConfirmed()
    {
        var hotel = await CreateHotelAsync(roomCount: 1);
        var checkIn = hotel.Today.AddDays(10);

        var first = await CreateAsync(NewBooking(hotel, checkIn, confirmedByGuest: false));
        var second = await CreateAsync(NewBooking(hotel, checkIn, confirmedByGuest: false));

        // Both are New: neither counts against availability, so the only room is still free (FR-09).
        Assert.Equal(BookingStatus.New, first.Status);
        Assert.Equal(BookingStatus.New, second.Status);
        Assert.Single(first.History);

        var confirmed = await (await api.Client.PostAsync($"{Url}/{first.Id}/confirm", null)).ReadAsync<BookingResponse>();
        Assert.Equal(BookingStatus.Confirmed, confirmed.Status);

        // FR-13: the second one is checked again under the lock and finds no room.
        var problem = await Problem.ReadAsync(await api.Client.PostAsync($"{Url}/{second.Id}/confirm", null), HttpStatusCode.Conflict);
        Assert.Equal(
            $"У готелі «{hotel.Hotel.Name}» немає вільних номерів категорії «{hotel.Category.Name}» на ніч з {checkIn:dd.MM.yyyy} на {checkIn.AddDays(1):dd.MM.yyyy}. Оберіть інші дати або категорію.",
            problem.Detail);
        Assert.Equal(BookingStatus.New, (await GetAsync(second.Id)).Status);
    }

    [Fact]
    public async Task SimultaneousRequestsNeverBookMoreRoomsThanTheHotelHas()
    {
        // UC-04 A3, figure 9.8: the requests wait for each other on the rate lock and count the rooms again.
        var hotel = await CreateHotelAsync(roomCount: 2);
        var checkIn = hotel.Today.AddDays(20);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => api.Client.PostJsonAsync(Url, NewBooking(hotel, checkIn, nights: 3, confirmedByGuest: true))));

        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        await using var db = api.CreateDbContext();
        Assert.Equal(2, await db.Bookings.CountAsync(b => b.HotelId == hotel.Hotel.Id && b.Status == BookingStatus.Confirmed));
    }

    [Fact]
    public async Task LastRoomGoesToOneOfTwoSimultaneousRequests()
    {
        var hotel = await CreateHotelAsync(roomCount: 1);
        var checkIn = hotel.Today.AddDays(5);

        var responses = await Task.WhenAll(
            api.Client.PostJsonAsync(Url, NewBooking(hotel, checkIn, confirmedByGuest: true)),
            api.Client.PostJsonAsync(Url, NewBooking(hotel, checkIn, confirmedByGuest: true)));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
    }

    [Fact]
    public async Task CommitThatFailsAfterTheDatabaseCommittedDoesNotDoubleTheBooking()
    {
        // 10.2.2: the connection breaks after COMMIT; the strategy asks whether the booking is there and does not repeat it.
        var hotel = await CreateHotelAsync();
        var failure = new LostConnectionAfterCommit();
        var client = api.CreateClient(services =>
        {
            services.RemoveAll<DbContextOptions<ZatyshokDbContext>>();
            services.AddDbContext<ZatyshokDbContext>((scope, options) => options
                .UseZatyshokNpgsql(api.ConnectionString)
                .AddSaveInterceptors(scope)
                .AddInterceptors(failure));
        });

        failure.Armed = true;
        var booking = await (await client.PostJsonAsync(Url, NewBooking(hotel, hotel.Today.AddDays(3), confirmedByGuest: true)))
            .ReadAsync<BookingResponse>(HttpStatusCode.Created);

        Assert.True(failure.Fired);
        await using var db = api.CreateDbContext();
        Assert.Equal(booking.Id, (await db.Bookings.SingleAsync(b => b.HotelId == hotel.Hotel.Id)).Id);
    }

    [Theory]
    [InlineData("checkIn", "Дата заїзду не може бути ранішою за поточну дату готелю")]
    [InlineData("guestsCount", "Кількість гостей перевищує місткість категорії")]
    public async Task RulesThatNeedTheDatabaseGiveValidationProblems(string field, string message)
    {
        var hotel = await CreateHotelAsync();
        var request = field == "checkIn"
            ? NewBooking(hotel, hotel.Today.AddDays(-1))
            : NewBooking(hotel, hotel.Today.AddDays(1), guests: 3);

        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync(Url, request), HttpStatusCode.BadRequest);

        Assert.StartsWith(message, Assert.Single(problem.Errors![field]));
    }

    [Fact]
    public async Task RequestWithoutRequiredValuesGivesValidationProblem()
    {
        var problem = await Problem.ReadAsync(
            await api.Client.PostJsonAsync(Url, new { hotelId = Seed.Kyiv, checkIn = "2027-05-10", checkOut = "2027-05-10", source = "Portal" }),
            HttpStatusCode.BadRequest);

        Assert.Equal("Вкажіть категорію номерів.", Assert.Single(problem.Errors!["roomCategoryId"]));
        Assert.Equal("Вкажіть профіль гостя.", Assert.Single(problem.Errors!["guestId"]));
        Assert.Equal("Дата виїзду має бути пізнішою за дату заїзду.", Assert.Single(problem.Errors!["checkOut"]));
        Assert.Equal("Вкажіть кількість гостей.", Assert.Single(problem.Errors!["guestsCount"]));
        Assert.Equal("Джерело «Portal» — лише для бронювань, які гість створює на порталі.", Assert.Single(problem.Errors!["source"]));
    }

    [Fact]
    public async Task UnknownGuestGives404AndHotelOutsideTheScopeGives403()
    {
        var hotel = await CreateHotelAsync();
        var request = NewBooking(hotel, hotel.Today.AddDays(2));

        var unknownGuest = await Problem.ReadAsync(
            await api.Client.PostJsonAsync(Url, request with { GuestId = Guid.NewGuid() }), HttpStatusCode.NotFound);
        var otherHotel = await Problem.ReadAsync(
            await api.CreateClientForHotel(Seed.Kyiv).PostJsonAsync(Url, request), HttpStatusCode.Forbidden);

        Assert.Equal("Профіль гостя не знайдено.", unknownGuest.Detail);
        Assert.Equal("Цей готель поза вашою областю видимості.", otherHotel.Detail);
    }

    [Fact]
    public async Task ChangeOfDatesKeepsThePricesOfStayingNightsAndRecordsTheHistory()
    {
        var hotel = await CreateHotelAsync();
        var checkIn = hotel.Today.AddDays(10);
        var booking = await CreateAsync(NewBooking(hotel, checkIn, nights: 2, confirmedByGuest: true));

        // The tariff grows after the booking (UC-11): the nights already booked keep their price.
        await using (var db = api.CreateDbContext())
        {
            var rate = await db.Rates.SingleAsync(r => r.Id == hotel.Rate.Id);
            rate.BasePricePerNight = 3000m;
            await db.SaveChangesAsync();
        }

        var changed = await (await api.Client.PutJsonAsync($"{Url}/{booking.Id}", new
        {
            checkIn,
            checkOut = checkIn.AddDays(3),
            roomCategoryId = hotel.Category.Id,
            guestsCount = 2,
            wishes = "Дитяче ліжечко",
        })).ReadAsync<BookingResponse>();

        Assert.Equal([TestData.Price, TestData.Price, 3000m], changed.Nights.Select(n => n.Price));
        Assert.Equal(8000m, changed.TotalPrice);
        Assert.Equal(BookingStatus.Confirmed, changed.Status);
        var fields = changed.History.Where(h => h.EventType == BookingHistoryEventType.FieldChanged).ToDictionary(h => h.FieldName!);
        Assert.Equal((checkIn.AddDays(2).ToString("yyyy-MM-dd"), checkIn.AddDays(3).ToString("yyyy-MM-dd")), (fields["CheckOutDate"].OldValue, fields["CheckOutDate"].NewValue));
        Assert.Equal(("5000.00", "8000.00"), (fields["TotalPrice"].OldValue, fields["TotalPrice"].NewValue));
        Assert.Equal(("1", "2"), (fields["GuestsCount"].OldValue, fields["GuestsCount"].NewValue));
        Assert.Equal((null, "Дитяче ліжечко"), (fields["Wishes"].OldValue, fields["Wishes"].NewValue));

        // The check-in did not change, so neither did the cancellation deadline.
        Assert.False(fields.ContainsKey("FreeCancellationUntilUtc"));
    }

    [Fact]
    public async Task ChangedBookingFreesItsOwnNightsButNotOthers()
    {
        var hotel = await CreateHotelAsync(roomCount: 1);
        var checkIn = hotel.Today.AddDays(10);
        var booking = await CreateAsync(NewBooking(hotel, checkIn, nights: 2, confirmedByGuest: true));

        // One night later: the night it already has is not counted against it (UC-06, step 3).
        var moved = await (await api.Client.PutJsonAsync($"{Url}/{booking.Id}", Change(hotel, checkIn.AddDays(1), checkIn.AddDays(3))))
            .ReadAsync<BookingResponse>();
        Assert.Equal(checkIn.AddDays(1), moved.CheckInDate);
        Assert.Contains(moved.History, h => h.FieldName == "FreeCancellationUntilUtc");

        // Another booking takes the night before; moving back onto it is rejected and changes nothing (UC-06 A1).
        await CreateAsync(NewBooking(hotel, checkIn, confirmedByGuest: true));
        var problem = await Problem.ReadAsync(
            await api.Client.PutJsonAsync($"{Url}/{booking.Id}", Change(hotel, checkIn, checkIn.AddDays(2))), HttpStatusCode.Conflict);

        Assert.Contains("немає вільних номерів", problem.Detail);
        Assert.Equal(checkIn.AddDays(1), (await GetAsync(booking.Id)).CheckInDate);
    }

    [Fact]
    public async Task OperatorCancelsWithAReasonAndTheRoomBecomesAvailable()
    {
        var hotel = await CreateHotelAsync(roomCount: 1);
        var checkIn = hotel.Today.AddDays(7);
        var booking = await CreateAsync(NewBooking(hotel, checkIn, confirmedByGuest: true));

        var withoutReason = await Problem.ReadAsync(
            await api.Client.PostJsonAsync($"{Url}/{booking.Id}/cancel", new { reason = " " }), HttpStatusCode.BadRequest);
        var cancelled = await (await api.Client.PostJsonAsync($"{Url}/{booking.Id}/cancel", new { reason = "Гість змінив плани" }))
            .ReadAsync<BookingResponse>();
        var again = await Problem.ReadAsync(
            await api.Client.PostJsonAsync($"{Url}/{booking.Id}/cancel", new { reason = "Ще раз" }), HttpStatusCode.Conflict);

        Assert.Equal("Вкажіть причину скасування.", Assert.Single(withoutReason.Errors!["reason"]));
        Assert.Equal((BookingStatus.Cancelled, "Гість змінив плани"), (cancelled.Status, cancelled.CancellationReason));
        var last = cancelled.History[^1];
        Assert.Equal((BookingHistoryEventType.StatusChanged, "Confirmed", "Cancelled", "Гість змінив плани"), (last.EventType, last.OldValue, last.NewValue, last.Comment));
        Assert.Equal("Бронювання: дію «скасувати» заборонено в стані «скасоване».", again.Detail);

        // UC-07, postcondition: the night is free again.
        Assert.Equal(BookingStatus.Confirmed, (await CreateAsync(NewBooking(hotel, checkIn, confirmedByGuest: true))).Status);
    }

    [Fact]
    public async Task ListFiltersByHotelStatusGuestAndNumber()
    {
        var hotel = await CreateHotelAsync(roomCount: 2);
        var checkIn = hotel.Today.AddDays(30);
        var later = await CreateAsync(NewBooking(hotel, checkIn.AddDays(2), confirmedByGuest: true));
        var earlier = await CreateAsync(NewBooking(hotel, checkIn, confirmedByGuest: false));

        var all = await ListAsync($"hotelId={hotel.Hotel.Id}");
        var confirmed = await ListAsync($"hotelId={hotel.Hotel.Id}&status=Confirmed");
        var byGuest = await ListAsync($"hotelId={hotel.Hotel.Id}&guestLastName=петр");
        var otherGuest = await ListAsync($"hotelId={hotel.Hotel.Id}&guestLastName=Коваленко");
        var byNumber = await ListAsync($"number={later.Number}");
        var byCheckIn = await ListAsync($"hotelId={hotel.Hotel.Id}&checkInFrom={checkIn.AddDays(1):yyyy-MM-dd}&checkInTo={checkIn.AddDays(2):yyyy-MM-dd}");

        Assert.Equal([earlier.Id, later.Id], all.Items.Select(b => b.Id));
        Assert.Equal(later.Id, Assert.Single(confirmed.Items).Id);
        Assert.Equal(2, byGuest.TotalCount);
        Assert.Empty(otherGuest.Items);
        Assert.Equal(later.Id, Assert.Single(byNumber.Items).Id);
        Assert.Equal(later.Id, Assert.Single(byCheckIn.Items).Id);
        Assert.Equal("Петренко Іван", all.Items[0].GuestName);
    }

    [Fact]
    public async Task ReceptionistOfAnotherHotelSeesNeitherTheListNorTheCard()
    {
        var hotel = await CreateHotelAsync();
        var booking = await CreateAsync(NewBooking(hotel, hotel.Today.AddDays(4)));
        var kyiv = api.CreateClientForHotel(Seed.Kyiv);

        await Problem.ReadAsync(await kyiv.GetAsync($"{Url}?hotelId={hotel.Hotel.Id}"), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await kyiv.GetAsync($"{Url}/{booking.Id}"), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await kyiv.PostJsonAsync($"{Url}/{booking.Id}/cancel", new { reason = "Помилка" }), HttpStatusCode.NotFound);
        var own = await (await kyiv.GetAsync($"{Url}?pageSize=100")).ReadAsync<PagedResponse<BookingSummaryResponse>>();
        Assert.All(own.Items, b => Assert.Equal(Seed.Kyiv, b.HotelId));
    }

    [Fact]
    public async Task SeededBookingsOfLvivAreThere()
    {
        var confirmed = await GetAsync(Seed.ConfirmedLvivBooking);
        var waiting = await GetAsync(Seed.NewLvivBooking);

        Assert.Equal((BookingStatus.Confirmed, "Затишок Львів", "Коваленко Олена Миколаївна", "ТОВ «Приклад Консалт»"),
            (confirmed.Status, confirmed.HotelName, confirmed.GuestName, confirmed.CorporateClientName));
        Assert.Equal(4400m, confirmed.TotalPrice);
        Assert.Equal(BookingStatus.New, waiting.Status);
    }

    private static NewBookingBody NewBooking(TestHotel hotel, DateOnly checkIn, int nights = 1, bool confirmedByGuest = false, int guests = 1, string? wishes = null)
        => new(hotel.Hotel.Id, hotel.Category.Id, hotel.Guest.Id, checkIn, checkIn.AddDays(nights), guests, "Phone", wishes, confirmedByGuest);

    private static object Change(TestHotel hotel, DateOnly checkIn, DateOnly checkOut)
        => new { checkIn, checkOut, roomCategoryId = hotel.Category.Id, guestsCount = 1 };

    private async Task<BookingResponse> CreateAsync(NewBookingBody body)
        => await (await api.Client.PostJsonAsync(Url, body)).ReadAsync<BookingResponse>(HttpStatusCode.Created);

    private async Task<BookingResponse> GetAsync(Guid id)
        => await (await api.Client.GetAsync($"{Url}/{id}")).ReadAsync<BookingResponse>();

    private async Task<PagedResponse<BookingSummaryResponse>> ListAsync(string query)
        => await (await api.Client.GetAsync($"{Url}?{query}")).ReadAsync<PagedResponse<BookingSummaryResponse>>();

    private async Task<TestHotel> CreateHotelAsync(int roomCount = 1)
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelAsync(db, roomCount);
    }

    private sealed record NewBookingBody(
        Guid HotelId, Guid RoomCategoryId, Guid GuestId, DateOnly CheckIn, DateOnly CheckOut, int GuestsCount, string Source, string? Wishes, bool ConfirmedByGuest);

    /// <summary>
    /// Once armed, breaks the connection right after the database has committed: the client sees a failed commit
    /// of a transaction that is in fact saved, the ambiguous case of 10.2.2.
    /// </summary>
    private sealed class LostConnectionAfterCommit : DbTransactionInterceptor
    {
        public volatile bool Armed;
        public volatile bool Fired;

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (!Armed)
            {
                return Task.CompletedTask;
            }

            Armed = false;
            Fired = true;
            throw new NpgsqlException("Connection lost during COMMIT.", new IOException("Connection reset by peer."));
        }
    }
}
