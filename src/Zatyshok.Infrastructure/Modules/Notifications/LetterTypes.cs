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

    /// <summary>The link that confirms the email of a guest registered on the portal (UC-01 step 3).</summary>
    public const string EmailConfirmation = nameof(EmailConfirmation);

    /// <summary>The one-time link that sets a new password (UC-03 step 2).</summary>
    public const string PasswordReset = nameof(PasswordReset);

    /// <summary>The temporary password of a new staff account or after a reset by the administrator (UC-10).</summary>
    public const string TemporaryPassword = nameof(TemporaryPassword);

    /// <summary>Type of the related entity of an account letter.</summary>
    public const string UserEntity = "User";

    /// <summary>A room went out of order, and its category has more bookings than rooms on some nights (UC-16 A2).</summary>
    public const string RoomShortage = nameof(RoomShortage);

    /// <summary>Type of the related entity of a letter about a fault.</summary>
    public const string MaintenanceIssueEntity = "MaintenanceIssue";
}
