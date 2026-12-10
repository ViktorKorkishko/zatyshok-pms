using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Identity.Events;

/// <summary>
/// A guest registered on the portal (UC-01, table 9.7): Guests creates the profile in the same transaction,
/// Notifications queues the letter with the confirmation link. The token is in the event only for the letter: the
/// database keeps its hash.
/// </summary>
public sealed record GuestRegistered(
    Guid UserId,
    string Email,
    string LastName,
    string FirstName,
    string? Phone,
    string ConfirmationToken,
    DateTime OccurredAtUtc) : IDomainEvent;

/// <summary>A user asked to reset the forgotten password (UC-03, table 9.7): Notifications queues the letter with the link.</summary>
/// <param name="IsStaff">The link leads to the staff workplace, otherwise to the guest portal.</param>
public sealed record PasswordResetRequested(Guid UserId, string Email, bool IsStaff, string Token, DateTime OccurredAtUtc) : IDomainEvent;

/// <summary>
/// The administrator created a staff account or reset its password (UC-10): Notifications sends the temporary
/// password, which the user changes at the first login.
/// </summary>
public sealed record TemporaryPasswordIssued(
    Guid UserId,
    string Email,
    string FullName,
    string TemporaryPassword,
    bool IsNewAccount,
    DateTime OccurredAtUtc) : IDomainEvent;

/// <summary>
/// A guest account was deleted because its email was not confirmed in 24 hours (UC-01 A2, table 9.7): Guests deletes
/// the profile made at the registration, or only unlinks it when <paramref name="KeepGuestProfile"/> is set, because
/// bookings already refer to it.
/// </summary>
public sealed record UnconfirmedAccountDeleted(Guid UserId, bool KeepGuestProfile, DateTime OccurredAtUtc) : IDomainEvent;
