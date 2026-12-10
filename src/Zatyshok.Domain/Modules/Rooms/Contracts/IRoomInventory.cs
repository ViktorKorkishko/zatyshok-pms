using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Rooms.Contracts;

/// <summary>Rooms of a pair «hotel – category» that can be sold (12.8.2): active and not out of order.</summary>
/// <param name="Count">How many such rooms the pair has.</param>
/// <param name="Amenities">
/// Amenities that every one of these rooms has (FR-10). A guest books a category and gets one of its rooms
/// at check-in (FR-19), so only what all the rooms have is promised.
/// </param>
public sealed record SellableRooms(Guid HotelId, Guid RoomCategoryId, int Count, IReadOnlyList<string> Amenities);

/// <summary>A room as other modules see it (FR-06, FR-07).</summary>
/// <param name="Status">The state of figure 6.2: Free, Reserved, Occupied, Dirty or OutOfOrder.</param>
/// <param name="IsActive">A deactivated room is not sold and not occupied (UC-08).</param>
public sealed record RoomInfo(Guid Id, Guid HotelId, Guid RoomCategoryId, string Number, int Floor, string Status, bool IsActive)
{
    public const string Free = "Free";
    public const string Reserved = "Reserved";
    public const string Occupied = "Occupied";
    public const string Dirty = "Dirty";
    public const string OutOfOrder = "OutOfOrder";
}

/// <summary>
/// Public contract of the module «Номерний фонд і тарифи» (table 9.6): the room inventory for other
/// modules, which may not read the rooms.* tables themselves (9.4.1, rule 1): the sellable rooms of the
/// availability search, the rate lock of 12.8.2 for the bookings, the rooms of a hotel and the state changes of
/// figure 6.2 that the front desk and housekeeping make (FR-07). A state change is made on the room in the shared
/// context, so the caller's SaveChanges writes it in the caller's transaction; a forbidden transition throws
/// <see cref="InvalidTransitionException"/> or <see cref="DomainException"/> with the reason (409).
/// </summary>
public interface IRoomInventory
{
    /// <summary>
    /// Locks the rate row of the pair «hotel – category» until the caller's transaction ends (12.8.2, listing 12.1,
    /// step 1): a second booking of the same pair waits here and then counts the rooms again. The caller has started
    /// the transaction (READ COMMITTED) on the context of the request, which the modules share.
    /// </summary>
    Task LockRateAsync(Guid hotelId, Guid roomCategoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Reserved → Free for the room pre-assigned to a booking that is cancelled (UC-07) or becomes a no-show. The
    /// room changes in the shared context, so the caller's SaveChanges writes it in the same transaction.
    /// </summary>
    /// <exception cref="NotFoundException">There is no such room.</exception>
    Task ReleaseReservedRoomAsync(Guid roomId, CancellationToken cancellationToken);

    /// <summary>
    /// Sellable rooms of every pair of <paramref name="hotelIds"/> × <paramref name="roomCategoryIds"/>, by the
    /// rule of listing 12.1: active rooms that are not out of order (FR-09). A room in any other state (free,
    /// reserved, occupied, dirty) counts: which nights it is taken is decided by the bookings, not by its
    /// current state. A pair without sellable rooms is not in the result.
    /// </summary>
    Task<IReadOnlyList<SellableRooms>> GetSellableRoomsAsync(
        IReadOnlyCollection<Guid> hotelIds, IReadOnlyCollection<Guid> roomCategoryIds, CancellationToken cancellationToken);

    /// <summary>The room, active or not, or null when there is no such room.</summary>
    Task<RoomInfo?> FindRoomAsync(Guid roomId, CancellationToken cancellationToken);

    /// <summary>The rooms of the given ids that exist, in any order (e.g. the rooms of a page of cleaning tasks).</summary>
    Task<IReadOnlyList<RoomInfo>> GetRoomsAsync(IReadOnlyCollection<Guid> roomIds, CancellationToken cancellationToken);

    /// <summary>All rooms of the hotel, active or not, by floor and number (the hotel dashboard, FR-22).</summary>
    Task<IReadOnlyList<RoomInfo>> GetHotelRoomsAsync(Guid hotelId, CancellationToken cancellationToken);

    /// <summary>Free → Reserved: the room is pre-assigned to a booking arriving today (FR-19).</summary>
    /// <exception cref="NotFoundException">There is no such room.</exception>
    Task ReserveRoomAsync(Guid roomId, CancellationToken cancellationToken);

    /// <summary>
    /// Free, or Reserved for this booking, → Occupied: check-in (UC-12). <paramref name="reservedForThisBooking"/>
    /// tells whether the booking holds the room as its pre-assignment.
    /// </summary>
    /// <exception cref="NotFoundException">There is no such room.</exception>
    Task OccupyRoomAsync(Guid roomId, bool reservedForThisBooking, CancellationToken cancellationToken);

    /// <summary>Occupied → Dirty: check-out (UC-13).</summary>
    /// <exception cref="NotFoundException">There is no such room.</exception>
    Task VacateRoomAsync(Guid roomId, CancellationToken cancellationToken);

    /// <summary>
    /// Dirty → Free after a finished cleaning task (FR-29); a room in another state does not change (an occupied room
    /// after a routine cleaning, or a room out of order). Returns whether the room became free.
    /// </summary>
    /// <exception cref="NotFoundException">There is no such room.</exception>
    Task<bool> MarkRoomCleanAsync(Guid roomId, CancellationToken cancellationToken);

    /// <summary>
    /// Free or Dirty → OutOfOrder: a fault is registered (FR-30, UC-16). The caller holds the rate lock of the room's
    /// pair (<see cref="LockRateAsync"/>), because the room leaves the availability.
    /// </summary>
    /// <exception cref="NotFoundException">There is no such room.</exception>
    Task MarkRoomOutOfOrderAsync(Guid roomId, CancellationToken cancellationToken);

    /// <summary>OutOfOrder → Dirty: the fault is fixed (FR-30).</summary>
    /// <exception cref="NotFoundException">There is no such room.</exception>
    Task ReturnRoomToServiceAsync(Guid roomId, CancellationToken cancellationToken);
}
