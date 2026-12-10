using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Guests;

/// <summary>
/// Editable fields of a guest profile (FR-23). Document type and number come together (CK_Guests_Document);
/// the API has checked the formats and that the profile has a phone or an email.
/// </summary>
public record GuestData(
    string LastName,
    string FirstName,
    string? MiddleName,
    DateOnly? BirthDate,
    string? Citizenship,
    DocumentType? DocumentType,
    string? DocumentNumber,
    string? Phone,
    string? Email,
    string? Preferences,
    string? StaffNotes);

/// <summary>
/// Filters of the guest search (FR-24); null means "any". The last name is a prefix, the other values are
/// compared whole: a phone in any notation, an email ignoring case.
/// </summary>
public record GuestFilter(string? LastName, string? Phone, string? Email, string? DocumentNumber);

/// <summary>
/// Guest profiles for the staff (FR-23, FR-24, UC-09): search, card, creation by an operator and changes. A
/// profile belongs to the whole network, not to a hotel, so it has no hotel scope: a guest of Kyiv may stay in
/// Lviv. Which roles see the document data (NFR-09) is decided by the API after sign-in.
/// </summary>
public class GuestService(ZatyshokDbContext db, TimeProvider time, ILogger<GuestService> logger)
{
    public Task<PagedList<Guest>> ListAsync(GuestFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        // An anonymized profile has placeholders instead of data (UC-09): there is nothing to find in it.
        var query = db.Guests.AsNoTracking().Where(g => g.AnonymizedAtUtc == null);

        if (!string.IsNullOrWhiteSpace(filter.LastName))
        {
            // lower() of the column uses its Ukrainian collation, so «петр» finds «Петренко» (12.1.3).
            var lastName = filter.LastName.Trim().ToLowerInvariant();
            query = query.Where(g => g.LastName.ToLower().StartsWith(lastName));
        }

        if (!string.IsNullOrWhiteSpace(filter.Phone))
        {
            var phone = GuestContacts.NormalizePhone(filter.Phone);
            query = query.Where(g => g.Phone == phone);
        }

        if (!string.IsNullOrWhiteSpace(filter.Email))
        {
            var email = GuestContacts.NormalizeEmail(filter.Email);
            query = query.Where(g => g.Email == email);
        }

        if (!string.IsNullOrWhiteSpace(filter.DocumentNumber))
        {
            var documentNumber = filter.DocumentNumber.Trim();
            query = query.Where(g => g.DocumentNumber == documentNumber);
        }

        return query
            .OrderBy(g => g.LastName).ThenBy(g => g.FirstName).ThenBy(g => g.MiddleName).ThenBy(g => g.Id)
            .ToPagedListAsync(page, cancellationToken);
    }

    public async Task<Guest> GetAsync(Guid id, CancellationToken cancellationToken)
        => await db.Guests.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, cancellationToken) ?? throw NotFound();

    /// <summary>
    /// A profile created by an operator, without a portal account (UC-05, step 2). A profile with the same
    /// phone or email is not rejected: relatives may share a phone, so the operator searches first (UC-09 A1).
    /// </summary>
    public async Task<Guest> CreateAsync(GuestData data, CancellationToken cancellationToken)
    {
        var guest = new Guest { LastName = data.LastName, FirstName = data.FirstName, CreatedAtUtc = Now() };
        Apply(guest, data);
        db.Guests.Add(guest);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Guest profile {GuestId} created.", guest.Id);
        return guest;
    }

    /// <summary>Replaces the editable fields of the profile; an anonymized profile is not changed (UC-09).</summary>
    /// <param name="keepDocument">
    /// Keep the document of the profile instead of the one of <paramref name="data"/>: the user may not see it (NFR-09).
    /// </param>
    public async Task<Guest> UpdateAsync(Guid id, GuestData data, CancellationToken cancellationToken, bool keepDocument = false)
    {
        var guest = await db.Guests.SingleOrDefaultAsync(g => g.Id == id, cancellationToken) ?? throw NotFound();
        if (guest.AnonymizedAtUtc is not null)
        {
            throw new DomainException("Профіль гостя знеособлено: його дані не змінюються.");
        }

        Apply(guest, keepDocument ? data with { DocumentType = guest.DocumentType, DocumentNumber = guest.DocumentNumber } : data);
        guest.UpdatedAtUtc = Now();
        await db.SaveChangesAsync(cancellationToken);

        // Personal data stays out of the log (NFR-09): only the id.
        logger.LogInformation("Guest profile {GuestId} updated.", guest.Id);
        return guest;
    }

    private static void Apply(Guest guest, GuestData data)
    {
        guest.LastName = data.LastName.Trim();
        guest.FirstName = data.FirstName.Trim();
        guest.MiddleName = Text.OrNull(data.MiddleName);
        guest.BirthDate = data.BirthDate;
        guest.Citizenship = Text.OrNull(data.Citizenship)?.ToUpperInvariant();

        // Both or neither (CK_Guests_Document); the API has checked that they come together.
        var documentNumber = Text.OrNull(data.DocumentNumber);
        guest.DocumentType = documentNumber is null ? null : data.DocumentType;
        guest.DocumentNumber = data.DocumentType is null ? null : documentNumber;

        guest.Phone = Text.OrNull(data.Phone) is { } phone ? GuestContacts.NormalizePhone(phone) : null;
        guest.Email = Text.OrNull(data.Email) is { } email ? GuestContacts.NormalizeEmail(email) : null;
        guest.Preferences = Text.OrNull(data.Preferences);
        guest.StaffNotes = Text.OrNull(data.StaffNotes);
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    private static NotFoundException NotFound() => new("Профіль гостя не знайдено.");
}
