using System.Net;
using Microsoft.EntityFrameworkCore;
using Zatyshok.Api.Modules.Bookings;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Modules.Notifications;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// Letters about bookings (FR-39, UC-22, table 9.7): the handlers of the booking events queue them in the outbox in
/// the transaction of the booking, with the details and the cancellation terms. Each test books in a hotel of its own.
/// </summary>
[Trait("Category", "Integration")]
public class BookingLettersTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/bookings";
    private const string Nbsp = " ";

    [Fact]
    public async Task ConfirmedBookingQueuesTheConfirmationLetter()
    {
        var (hotel, guest) = await CreateHotelWithGuestAsync();
        var checkIn = hotel.Today.AddDays(10);

        var booking = await CreateAsync(hotel, guest, checkIn, nights: 2, confirmedByGuest: true);

        var letter = Assert.Single(await LettersAsync(booking.Id));
        Assert.Equal((LetterTypes.BookingConfirmed, guest.Email, OutboxMessageStatus.Pending), (letter.Type, letter.Recipient, letter.Status));
        Assert.Equal(($"BookingConfirmed:{booking.Id}", "Booking"), (letter.DeduplicationKey, letter.RelatedEntityType));
        Assert.Equal($"Бронювання № {booking.Number} підтверджено – {hotel.Hotel.Name}", letter.Subject);
        Assert.Contains($"Ваше бронювання № {booking.Number} підтверджено.", letter.Body);
        Assert.Contains($"Готель: {hotel.Hotel.Name}, Київ, вул. Тестова, 1", letter.Body);
        Assert.Contains($"Заїзд: {checkIn:dd.MM.yyyy}, з 14:00", letter.Body);
        Assert.Contains($"Виїзд: {checkIn.AddDays(2):dd.MM.yyyy}", letter.Body);
        Assert.Contains($"Категорія номера: {hotel.Category.Name}", letter.Body);
        Assert.Contains($"Вартість: 5{Nbsp}000,00{Nbsp}грн", letter.Body);

        // FR-15: 18:00 hotel time of the day before check-in.
        Assert.Contains($"Безкоштовне скасування: до 18:00 {checkIn.AddDays(-1):dd.MM.yyyy} за часом готелю.", letter.Body);
    }

    [Fact]
    public async Task NewBookingGetsTheLetterOnlyWhenConfirmed()
    {
        var (hotel, guest) = await CreateHotelWithGuestAsync();
        var checkIn = hotel.Today.AddDays(5);
        var booking = await CreateAsync(hotel, guest, checkIn);

        await (await api.Client.PutJsonAsync($"{Url}/{booking.Id}", Change(hotel, checkIn, checkIn.AddDays(2)))).ReadAsync<BookingResponse>();
        Assert.Empty(await LettersAsync(booking.Id));

        await (await api.Client.PostAsync($"{Url}/{booking.Id}/confirm", null)).ReadAsync<BookingResponse>();
        var letter = Assert.Single(await LettersAsync(booking.Id));
        Assert.Equal(LetterTypes.BookingConfirmed, letter.Type);
        Assert.Contains($"Виїзд: {checkIn.AddDays(2):dd.MM.yyyy}", letter.Body);
    }

    [Fact]
    public async Task ChangeOfConfirmedBookingQueuesALetterWithWhatChanged()
    {
        var (hotel, guest) = await CreateHotelWithGuestAsync();
        var checkIn = hotel.Today.AddDays(7);
        var booking = await CreateAsync(hotel, guest, checkIn, confirmedByGuest: true);

        await (await api.Client.PutJsonAsync($"{Url}/{booking.Id}", Change(hotel, checkIn, checkIn.AddDays(3)))).ReadAsync<BookingResponse>();

        var letter = Assert.Single(await LettersAsync(booking.Id), l => l.Type == LetterTypes.BookingChanged);
        Assert.Null(letter.DeduplicationKey);
        Assert.Contains($"У вашому бронюванні № {booking.Number} змінено: дати проживання, вартість. Актуальні умови:", letter.Body);
        Assert.Contains($"Виїзд: {checkIn.AddDays(3):dd.MM.yyyy}", letter.Body);
        Assert.Contains("Ночей: 3", letter.Body);
        Assert.Contains($"Вартість: 7{Nbsp}500,00{Nbsp}грн", letter.Body);
    }

    [Fact]
    public async Task CancellationOfConfirmedBookingQueuesALetterWithTheReason()
    {
        var (hotel, guest) = await CreateHotelWithGuestAsync();
        var booking = await CreateAsync(hotel, guest, hotel.Today.AddDays(4), confirmedByGuest: true);

        await (await api.Client.PostJsonAsync($"{Url}/{booking.Id}/cancel", new { reason = "Гість не вніс передоплату" })).ReadAsync<BookingResponse>();

        var letter = Assert.Single(await LettersAsync(booking.Id), l => l.Type == LetterTypes.BookingCancelled);
        Assert.Equal($"BookingCancelled:{booking.Id}", letter.DeduplicationKey);
        Assert.Equal($"Бронювання № {booking.Number} скасовано – {hotel.Hotel.Name}", letter.Subject);
        Assert.Contains("Причина: Гість не вніс передоплату", letter.Body);
        Assert.Contains("щодо її повернення зверніться, будь ласка, до готелю", letter.Body);
        Assert.DoesNotContain("Безкоштовне скасування", letter.Body);
    }

    [Fact]
    public async Task CancellationOfNewBookingQueuesNoLetter()
    {
        var (hotel, guest) = await CreateHotelWithGuestAsync();
        var booking = await CreateAsync(hotel, guest, hotel.Today.AddDays(4));

        await (await api.Client.PostJsonAsync($"{Url}/{booking.Id}/cancel", new { reason = "Дубль" })).ReadAsync<BookingResponse>();

        Assert.Empty(await LettersAsync(booking.Id));
    }

    [Fact]
    public async Task GuestWithoutEmailGetsNoLetter()
    {
        var hotel = await CreateHotelAsync();

        var booking = await CreateAsync(hotel, hotel.Guest, hotel.Today.AddDays(3), confirmedByGuest: true);

        Assert.Null(hotel.Guest.Email);
        Assert.Empty(await LettersAsync(booking.Id));
    }

    [Fact]
    public async Task LetterForTodaysCheckInSaysTheFreeCancellationIsOver()
    {
        var (hotel, guest) = await CreateHotelWithGuestAsync();
        var checkIn = hotel.Today;

        var booking = await CreateAsync(hotel, guest, checkIn, confirmedByGuest: true);

        var letter = Assert.Single(await LettersAsync(booking.Id));
        Assert.Contains(
            $"Термін безкоштовного скасування минув (18:00 {checkIn.AddDays(-1):dd.MM.yyyy} за часом готелю): скасувати бронювання можна лише через готель.",
            letter.Body);
    }

    [Fact]
    public async Task BookingCardShowsTheDeliveryOfItsLetters()
    {
        var (hotel, guest) = await CreateHotelWithGuestAsync();
        var booking = await CreateAsync(hotel, guest, hotel.Today.AddDays(7), confirmedByGuest: true);
        await (await api.Client.PostJsonAsync($"{Url}/{booking.Id}/cancel", new { reason = "Змінилися плани" })).ReadAsync<BookingResponse>();

        var queued = await (await api.Client.GetAsync($"{Url}/{booking.Id}")).ReadAsync<BookingResponse>();
        Assert.Equal(
            [(LetterTypes.BookingConfirmed, "Pending", 0), (LetterTypes.BookingCancelled, "Pending", 0)],
            queued.Letters.Select(l => (l.Type, l.Status, l.AttemptCount)));

        // UC-22 A1: the Worker sent the first letter and gave up on the second one.
        var sentAt = DateTime.UtcNow;
        await using (var db = api.CreateDbContext())
        {
            var letters = await db.OutboxMessages.Where(m => m.RelatedEntityId == booking.Id).OrderBy(m => m.CreatedAtUtc).ToListAsync();
            letters[0].MarkSent(sentAt);
            letters[1].MarkAttemptFailed("550 mailbox unavailable", sentAt, maxAttempts: 1);
            await db.SaveChangesAsync();
        }

        var card = await (await api.Client.GetAsync($"{Url}/{booking.Id}")).ReadAsync<BookingResponse>();
        Assert.Equal(
            [(LetterTypes.BookingConfirmed, "Sent", 1), (LetterTypes.BookingCancelled, "Failed", 1)],
            card.Letters.Select(l => (l.Type, l.Status, l.AttemptCount)));
        Assert.NotNull(card.Letters[0].SentAtUtc);
        Assert.Null(card.Letters[1].SentAtUtc);
    }

    [Theory]
    [InlineData("0", "0,00")]
    [InlineData("950.5", "950,50")]
    [InlineData("1234567.89", "1 234 567,89")]
    public void MoneyIsWrittenTheUkrainianWay(string amount, string expected)
        => Assert.Equal($"{expected}{Nbsp}грн", BookingLetterText.FormatMoney(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    private async Task<List<OutboxMessage>> LettersAsync(Guid bookingId)
    {
        await using var db = api.CreateDbContext();
        return await db.OutboxMessages.Where(m => m.RelatedEntityId == bookingId).OrderBy(m => m.CreatedAtUtc).ToListAsync();
    }

    private async Task<BookingResponse> CreateAsync(TestHotel hotel, Guest guest, DateOnly checkIn, int nights = 1, bool confirmedByGuest = false)
    {
        var body = new
        {
            hotelId = hotel.Hotel.Id,
            roomCategoryId = hotel.Category.Id,
            guestId = guest.Id,
            checkIn,
            checkOut = checkIn.AddDays(nights),
            guestsCount = 1,
            source = "Phone",
            confirmedByGuest,
        };
        return await (await api.Client.PostJsonAsync(Url, body)).ReadAsync<BookingResponse>(HttpStatusCode.Created);
    }

    private static object Change(TestHotel hotel, DateOnly checkIn, DateOnly checkOut)
        => new { checkIn, checkOut, roomCategoryId = hotel.Category.Id, guestsCount = 1 };

    private async Task<TestHotel> CreateHotelAsync()
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelAsync(db);
    }

    private async Task<(TestHotel Hotel, Guest Guest)> CreateHotelWithGuestAsync()
    {
        await using var db = api.CreateDbContext();
        var hotel = await TestData.CreateHotelAsync(db);
        var guest = new Guest { LastName = "Шевчук", FirstName = "Марія", Email = $"guest-{TestData.Unique()}@example.com" };
        db.Guests.Add(guest);
        await db.SaveChangesAsync();
        return (hotel, guest);
    }
}
