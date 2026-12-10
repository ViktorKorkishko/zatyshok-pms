using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Bookings.Contracts;

/// <summary>
/// Public contract of the module «Бронювання» for the front desk (table 9.6): the changes of a booking that the
/// check-in and the check-out make (FR-19 – FR-21, UC-12, UC-13). Each method changes the booking tracked by the
/// context of the request and records its history (FR-17); the caller changes the room, the invoice and saves
/// everything in one transaction. The author of the history records is the signed-in user.
/// </summary>
/// <remarks>
/// The booking may be one of any hotel: the front desk finds it through <see cref="IBookingDirectory"/> and applies
/// the hotel scope first. A forbidden transition throws an InvalidTransitionException (409).
/// </remarks>
public interface IStayDesk
{
    /// <summary>
    /// Pre-assigns the room on the arrival day (FR-19): Confirmed, the check-in date is the hotel's date, the room is of
    /// the booked category. The caller moves the room Free → Reserved.
    /// </summary>
    Task AssignRoomAsync(Guid bookingId, Guid roomId, Guid roomCategoryId, DateOnly hotelToday, CancellationToken cancellationToken);

    /// <summary>Removes the pre-assignment; the caller moves the room Reserved → Free.</summary>
    Task UnassignRoomAsync(Guid bookingId, CancellationToken cancellationToken);

    /// <summary>
    /// Check-in to a room of another category at the prices of the booked one (UC-12 A1). Takes the rate lock of the
    /// target category and checks its availability on every night of the stay without this booking (12.8.2), then
    /// changes the category of the booking; the night prices stay.
    /// </summary>
    /// <exception cref="NoAvailabilityException">The category has no free room on a night of the stay.</exception>
    Task UpgradeAsync(Guid bookingId, Guid roomCategoryId, DateOnly hotelToday, string? comment, CancellationToken cancellationToken);

    /// <summary>Confirmed → CheckedIn in the given room (FR-19); the caller moves the room to Occupied.</summary>
    Task CheckInAsync(Guid bookingId, Guid roomId, Guid roomCategoryId, DateOnly hotelToday, CancellationToken cancellationToken);

    /// <summary>
    /// Early departure (UC-13 A1): the nights from <paramref name="newCheckOutDate"/> on are removed. Returns the
    /// nights that stay, for the invoice.
    /// </summary>
    Task<IReadOnlyList<NightPrice>> ShortenStayAsync(Guid bookingId, DateOnly newCheckOutDate, DateOnly hotelToday, CancellationToken cancellationToken);

    /// <summary>
    /// CheckedIn → Completed (FR-20). The event BookingCompleted makes Housekeeping create the cleaning task in the
    /// same transaction; the caller moves the room to Dirty and closes the invoice.
    /// </summary>
    Task CheckOutAsync(Guid bookingId, CancellationToken cancellationToken);
}
