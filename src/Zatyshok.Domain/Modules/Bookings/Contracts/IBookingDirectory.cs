using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Bookings.Contracts;

/// <summary>
/// A booking as other modules see it: the invoice of the stay (FR-31), the check-in and check-out of the front desk
/// (FR-19, FR-20) and its dashboard (FR-22). The state is a string with the values of the constants below, so that
/// other modules do not depend on the domain model of «Бронювання» (9.4.1, rule 2).
/// </summary>
/// <param name="RoomId">The room pre-assigned on the arrival day or occupied by the guest.</param>
/// <param name="Nights">The nights of the stay with the prices fixed in the booking (FR-08).</param>
public sealed record BookingInfo(
    Guid Id,
    long Number,
    Guid HotelId,
    Guid RoomCategoryId,
    Guid GuestId,
    Guid? CorporateClientId,
    Guid? RoomId,
    DateOnly CheckInDate,
    DateOnly CheckOutDate,
    int GuestsCount,
    string Status,
    decimal TotalPrice,
    IReadOnlyList<NightPrice> Nights)
{
    public const string New = "New";
    public const string Confirmed = "Confirmed";
    public const string CheckedIn = "CheckedIn";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string NoShow = "NoShow";
}

/// <summary>
/// Public contract of the module «Бронювання» for reading bookings (table 9.6): other modules may not read the
/// bookings.* tables themselves (9.4.1, rule 1). The hotel scope (FR-02) is the caller's: these methods see every
/// hotel.
/// </summary>
public interface IBookingDirectory
{
    /// <summary>The booking, or null when there is no such booking.</summary>
    Task<BookingInfo?> FindBookingAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>The bookings of the given ids that exist, in any order (e.g. the bookings of a page of invoices).</summary>
    Task<IReadOnlyList<BookingInfo>> GetBookingsAsync(IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken);

    /// <summary>Ids of all bookings of the hotel: the hotel filter of lists in other modules (e.g. the invoices).</summary>
    Task<IReadOnlyList<Guid>> GetHotelBookingIdsAsync(Guid hotelId, CancellationToken cancellationToken);

    /// <summary>
    /// The bookings of the front desk dashboard of a hotel on its date <paramref name="hotelToday"/> (FR-22):
    /// confirmed arrivals of the day and earlier ones not marked as no-show yet, and every checked-in stay.
    /// </summary>
    Task<IReadOnlyList<BookingInfo>> GetFrontDeskBookingsAsync(Guid hotelId, DateOnly hotelToday, CancellationToken cancellationToken);
}
