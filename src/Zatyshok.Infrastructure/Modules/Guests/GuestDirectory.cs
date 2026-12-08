using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Modules.Guests.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Guests;

/// <summary>Profiles and corporate clients for other modules (<see cref="IGuestDirectory"/>, table 9.6).</summary>
internal sealed class GuestDirectory(ZatyshokDbContext db) : IGuestDirectory
{
    public async Task<GuestInfo?> FindGuestAsync(Guid guestId, CancellationToken cancellationToken)
        => await db.Guests.AsNoTracking()
            .Where(g => g.Id == guestId)
            .Select(g => new GuestInfo(g.Id, g.LastName, g.FirstName, g.MiddleName, g.Phone, g.Email))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<GuestInfo>> GetGuestsAsync(IReadOnlyCollection<Guid> guestIds, CancellationToken cancellationToken)
    {
        var ids = guestIds.Distinct().ToArray();
        return await db.Guests.AsNoTracking()
            .Where(g => ids.Contains(g.Id))
            .Select(g => new GuestInfo(g.Id, g.LastName, g.FirstName, g.MiddleName, g.Phone, g.Email))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> FindGuestIdsByLastNameAsync(string lastName, CancellationToken cancellationToken)
    {
        // The same rule as the guest search (GuestService): a prefix, lower() by the Ukrainian collation.
        var prefix = lastName.Trim().ToLowerInvariant();
        return await db.Guests.AsNoTracking()
            .Where(g => g.AnonymizedAtUtc == null && g.LastName.ToLower().StartsWith(prefix))
            .Select(g => g.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<Guid?> FindGuestIdByUserAsync(Guid userId, CancellationToken cancellationToken)
        => await db.Guests.AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => (Guid?)g.Id)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<CorporateClientInfo?> FindCorporateClientAsync(Guid corporateClientId, CancellationToken cancellationToken)
        => await db.CorporateClients.AsNoTracking()
            .Where(c => c.Id == corporateClientId)
            .Select(c => new CorporateClientInfo(c.Id, c.Name, c.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
}
