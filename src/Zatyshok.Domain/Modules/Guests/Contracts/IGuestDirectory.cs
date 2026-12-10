namespace Zatyshok.Domain.Modules.Guests.Contracts;

/// <summary>A guest profile as other modules see it: the name for lists and cards, the contacts for letters (FR-39).</summary>
/// <param name="Email">Null when the guest has no email: then no letter is queued (UC-22 A2).</param>
/// <param name="HasDocument">The profile has the document type and number, without which the guest is not checked in (FR-23).</param>
public sealed record GuestInfo(Guid Id, string LastName, string FirstName, string? MiddleName, string? Phone, string? Email, bool HasDocument)
{
    /// <summary>Last name, first name and middle name, e.g. «Петренко Іван Олександрович».</summary>
    public string FullName => string.Join(' ', new[] { LastName, FirstName, MiddleName }.Where(p => !string.IsNullOrWhiteSpace(p)));
}

/// <summary>A corporate client as other modules see it (FR-26).</summary>
/// <param name="IsActive">A deactivated client takes no new bookings.</param>
public sealed record CorporateClientInfo(Guid Id, string Name, bool IsActive);

/// <summary>
/// Public contract of the module «Гості та корпоративні клієнти» (table 9.6): profiles and corporate clients
/// for other modules, which may not read the guests.* tables themselves (9.4.1, rule 1). Bookings uses it for
/// the guest of a new booking and the names in its lists, Notifications for the email of a letter, the front desk
/// for the document check at check-in (UC-12 A3).
/// </summary>
public interface IGuestDirectory
{
    /// <summary>The profile, or null when there is no such guest.</summary>
    Task<GuestInfo?> FindGuestAsync(Guid guestId, CancellationToken cancellationToken);

    /// <summary>The profiles of the given ids that exist, in any order (e.g. the guests of a page of bookings).</summary>
    Task<IReadOnlyList<GuestInfo>> GetGuestsAsync(IReadOnlyCollection<Guid> guestIds, CancellationToken cancellationToken);

    /// <summary>
    /// Ids of the guests whose last name starts with <paramref name="lastName"/>, ignoring case (the filter of the
    /// booking list, FR-18). Anonymized profiles have no last name to find (UC-09).
    /// </summary>
    Task<IReadOnlyList<Guid>> FindGuestIdsByLastNameAsync(string lastName, CancellationToken cancellationToken);

    /// <summary>
    /// The id of the profile linked to a portal account (UC-01), or null when the account has none: the guest's own
    /// bookings belong to it (FR-11, FR-18).
    /// </summary>
    Task<Guid?> FindGuestIdByUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The corporate client, active or not, or null when there is no such client.</summary>
    Task<CorporateClientInfo?> FindCorporateClientAsync(Guid corporateClientId, CancellationToken cancellationToken);
}
