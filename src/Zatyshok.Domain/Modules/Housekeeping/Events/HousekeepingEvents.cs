using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Housekeeping.Events;

/// <summary>A night with more bookings of the category than rooms to sell after a room went out of order.</summary>
/// <param name="Rooms">The rooms of the category that may be sold that night.</param>
/// <param name="Bookings">The confirmed and checked-in bookings of the category for the night.</param>
public sealed record ShortageNight(DateOnly Night, int Rooms, int Bookings);

/// <summary>
/// A fault put a room out of order, and now some nights ahead have more bookings of its category than rooms
/// (UC-16 A2, table 9.7): Notifications warns the managers of the hotel, who find another room or category for the
/// guests or speed up the repair.
/// </summary>
public sealed record RoomShortageFound(
    Guid MaintenanceIssueId,
    Guid HotelId,
    string HotelName,
    string RoomCategoryName,
    string RoomNumber,
    string Fault,
    IReadOnlyList<ShortageNight> Nights,
    DateTime OccurredAtUtc) : IDomainEvent;
