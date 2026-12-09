namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>Kinds of letters in the outbox (<c>OutboxMessage.Type</c>, table 12.22).</summary>
public static class LetterTypes
{
    /// <summary>The booking is confirmed: details and cancellation terms (FR-39, UC-04 step 7, UC-06 A2).</summary>
    public const string BookingConfirmed = nameof(BookingConfirmed);

    /// <summary>A confirmed booking changed: what changed and the current terms (FR-39, UC-06 step 5).</summary>
    public const string BookingChanged = nameof(BookingChanged);

    /// <summary>A confirmed booking is cancelled (FR-39, UC-07 step 3).</summary>
    public const string BookingCancelled = nameof(BookingCancelled);

    /// <summary>Type of the related entity of a booking letter: the card of the booking finds its letters by it (UC-22 A1).</summary>
    public const string BookingEntity = "Booking";
}
