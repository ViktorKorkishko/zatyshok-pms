using System.Globalization;
using System.Text;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Domain.Modules.Guests.Contracts;
using Zatyshok.Domain.Modules.Rooms.Contracts;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>What a booking letter is made of: the booking from the event and the names of the other modules.</summary>
internal sealed record BookingLetterData(BookingDetails Booking, HotelInfo Hotel, string CategoryName, GuestInfo Guest, DateTime NowUtc);

/// <summary>Subject and plain text of a letter.</summary>
internal sealed record Letter(string Subject, string Body);

/// <summary>
/// Texts of the booking letters (FR-39, UC-22): the hotel with its address, the dates with the check-in time, the
/// category, the number of guests, the cost and the cancellation terms, and the contacts of the hotel. Times are
/// hotel-local, as the guest sees them on the spot.
/// </summary>
internal static class BookingLetterText
{
    private const string Date = "dd.MM.yyyy";

    private static readonly NumberFormatInfo Money = new()
    {
        NumberGroupSeparator = " ",
        NumberDecimalSeparator = ",",
        NumberGroupSizes = [3],
    };

    // Field names of BookingChanged (the properties of Booking) as the guest reads them, in this order.
    private static readonly (string Field, string Text)[] ChangedFieldTexts =
    [
        ("CheckInDate", "дати проживання"),
        ("CheckOutDate", "дати проживання"),
        ("RoomCategoryId", "категорію номера"),
        ("GuestsCount", "кількість гостей"),
        ("TotalPrice", "вартість"),
        ("FreeCancellationUntilUtc", "термін безкоштовного скасування"),
        ("Wishes", "побажання"),
    ];

    public static Letter Confirmed(BookingLetterData data) => new(
        $"Бронювання № {data.Booking.Number} підтверджено – {data.Hotel.Name}",
        Compose(data, $"Ваше бронювання № {data.Booking.Number} підтверджено.", withTerms: true));

    public static Letter Changed(BookingLetterData data, IReadOnlyList<string> changedFields)
    {
        var changes = ChangedFieldTexts
            .Where(f => changedFields.Contains(f.Field))
            .Select(f => f.Text)
            .Distinct()
            .ToList();
        var what = changes.Count == 0 ? string.Empty : $": {string.Join(", ", changes)}";

        return new Letter(
            $"Бронювання № {data.Booking.Number} змінено – {data.Hotel.Name}",
            Compose(data, $"У вашому бронюванні № {data.Booking.Number} змінено{what}. Актуальні умови:", withTerms: true));
    }

    public static Letter Cancelled(BookingLetterData data, string? reason, bool byGuest)
    {
        var intro = new StringBuilder($"Ваше бронювання № {data.Booking.Number} скасовано");
        intro.Append(byGuest ? " за вашим запитом." : ".");
        if (!byGuest && !string.IsNullOrWhiteSpace(reason))
        {
            intro.Append($"\nПричина: {reason.Trim()}");
        }

        // What happens to a prepayment is agreed with the customer (UC-07, 12.5), so the letter points to the hotel.
        intro.Append("\n\nЯкщо ви вносили передоплату, щодо її повернення зверніться, будь ласка, до готелю.");

        return new Letter(
            $"Бронювання № {data.Booking.Number} скасовано – {data.Hotel.Name}",
            Compose(data, intro.ToString(), withTerms: false));
    }

    public static string FormatMoney(decimal amount) => $"{amount.ToString("#,0.00", Money)} грн";

    private static string Compose(BookingLetterData data, string intro, bool withTerms)
    {
        var booking = data.Booking;
        var hotel = data.Hotel;
        var nights = booking.CheckOutDate.DayNumber - booking.CheckInDate.DayNumber;

        var text = new StringBuilder();
        text.Append("Доброго дня!\n\n");
        text.Append(intro).Append("\n\n");
        text.Append($"Готель: {hotel.Name}, {hotel.City}, {hotel.Address}\n");
        text.Append($"Заїзд: {booking.CheckInDate.ToString(Date, CultureInfo.InvariantCulture)}, з {hotel.CheckInTime:HH\\:mm}\n");
        text.Append($"Виїзд: {booking.CheckOutDate.ToString(Date, CultureInfo.InvariantCulture)}\n");
        text.Append($"Ночей: {nights}\n");
        text.Append($"Категорія номера: {data.CategoryName}\n");
        text.Append($"Кількість гостей: {booking.GuestsCount}\n");
        text.Append($"Вартість: {FormatMoney(booking.TotalPrice)}\n");

        if (withTerms)
        {
            text.Append('\n').Append(CancellationTerms(data)).Append('\n');
        }

        var contacts = string.Join(", ", new[] { hotel.Phone, hotel.Email }.Where(c => !string.IsNullOrWhiteSpace(c)));
        if (contacts.Length > 0)
        {
            text.Append($"\nКонтакти готелю: {contacts}\n");
        }

        text.Append("\nЛист надіслано автоматично, відповідати на нього не потрібно.\n");
        text.Append("Мережа готелів «Затишок»");
        return text.ToString();
    }

    // FR-15: the guest cancels free of charge until the deadline; later only through the hotel (UC-07 A1).
    private static string CancellationTerms(BookingLetterData data)
    {
        var deadline = TimeZones.ToLocal(data.Booking.FreeCancellationUntilUtc, data.Hotel.TimeZoneId);
        var when = $"{deadline:HH\\:mm} {deadline.ToString(Date, CultureInfo.InvariantCulture)} за часом готелю";

        return data.NowUtc < data.Booking.FreeCancellationUntilUtc
            ? $"Безкоштовне скасування: до {when}. Пізніше скасувати бронювання можна лише через готель."
            : $"Термін безкоштовного скасування минув ({when}): скасувати бронювання можна лише через готель.";
    }
}
