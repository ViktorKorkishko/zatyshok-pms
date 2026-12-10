namespace Zatyshok.Domain.Modules.Notifications.Contracts;

/// <summary>A letter of the outbox as other modules see it: its kind and how its delivery went (UC-22 A1).</summary>
/// <param name="Type">BookingConfirmed, BookingChanged or BookingCancelled for a booking.</param>
/// <param name="Status">Pending, Sent or Failed (not delivered after the last attempt).</param>
public sealed record LetterInfo(Guid Id, string Type, string Status, int AttemptCount, DateTime CreatedAtUtc, DateTime? SentAtUtc);

/// <summary>
/// Public contract of the module «Сповіщення» (table 9.6): the letters about a record, for the mark «confirmation
/// sent» in the booking card (UC-20) and the sign of a letter that was not delivered (UC-22 A1).
/// </summary>
public interface ILetterLog
{
    /// <summary>The letters about the booking, oldest first; the body and the address are not shown.</summary>
    Task<IReadOnlyList<LetterInfo>> GetBookingLettersAsync(Guid bookingId, CancellationToken cancellationToken);
}
