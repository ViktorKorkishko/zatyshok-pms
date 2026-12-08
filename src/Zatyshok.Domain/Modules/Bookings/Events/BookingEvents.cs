using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Bookings.Events;

/// <summary>
/// The booking as other modules see it in an event: what the guest's letter shows (FR-39: hotel, dates,
/// category, cost, cancellation terms) and the ids to look up the hotel, the category and the guest through
/// their modules' contracts. A snapshot taken when the event happened.
/// </summary>
/// <param name="Number">Booking number shown to the guest (UC-04, step 7).</param>
/// <param name="FreeCancellationUntilUtc">End of free cancellation (FR-15).</param>
public sealed record BookingDetails(
    Guid BookingId,
    long Number,
    Guid HotelId,
    Guid RoomCategoryId,
    Guid GuestId,
    DateOnly CheckInDate,
    DateOnly CheckOutDate,
    int GuestsCount,
    decimal TotalPrice,
    DateTime FreeCancellationUntilUtc);

/// <summary>New → Confirmed (FR-11, FR-13): Notifications queues the confirmation letter (table 9.7).</summary>
public sealed record BookingConfirmed(BookingDetails Booking, DateTime OccurredAtUtc) : IDomainEvent;

/// <summary>
/// Dates, category, number of guests or wishes of a New or Confirmed booking changed (FR-14). One event per
/// save, however many fields changed: Notifications queues one letter, and Billing makes the accommodation lines of
/// an invoice opened by a prepayment match the nights (FR-31).
/// </summary>
/// <param name="IsConfirmed">The booking is confirmed, i.e. the guest has already got a confirmation letter.</param>
/// <param name="ChangedFields">Names of the changed fields, e.g. CheckOutDate, TotalPrice.</param>
/// <param name="Nights">The nights of the booking after the change, with their prices.</param>
public sealed record BookingChanged(
    BookingDetails Booking, bool IsConfirmed, IReadOnlyList<string> ChangedFields, IReadOnlyList<NightPrice> Nights, DateTime OccurredAtUtc)
    : IDomainEvent;

/// <summary>New or Confirmed → Cancelled (FR-15, UC-07): Notifications queues the cancellation letter.</summary>
/// <param name="WasConfirmed">The booking was confirmed before the cancellation.</param>
/// <param name="Reason">The operator's reason; empty when the guest cancelled.</param>
/// <param name="ByGuest">The guest cancelled the booking.</param>
public sealed record BookingCancelled(BookingDetails Booking, bool WasConfirmed, string? Reason, bool ByGuest, DateTime OccurredAtUtc)
    : IDomainEvent;

/// <summary>
/// CheckedIn → Completed (FR-20, UC-13): Housekeeping creates the cleaning task after departure in the same
/// transaction (FR-27, table 9.7).
/// </summary>
/// <param name="RoomId">The room the guest has left.</param>
public sealed record BookingCompleted(BookingDetails Booking, Guid RoomId, DateTime OccurredAtUtc) : IDomainEvent;
