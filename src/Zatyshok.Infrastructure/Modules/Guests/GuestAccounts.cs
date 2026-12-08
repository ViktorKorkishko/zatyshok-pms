using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Domain.Modules.Identity.Events;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Guests;

/// <summary>
/// The profile of a guest who registered on the portal (UC-01, postcondition): made in the transaction of the
/// account, linked to it and with the consent to the processing of personal data, which the registration requires
/// (NFR-09). A profile that an operator made earlier for the same person is not joined: the email is not
/// confirmed yet, and duplicates are allowed anyway (UC-09 A1).
/// <para>
/// When the account is deleted unconfirmed (UC-01 A2), its profile goes too, unless bookings already refer to it: then
/// the profile stays as one an operator made, without the account.
/// </para>
/// </summary>
internal sealed class GuestAccounts(ZatyshokDbContext db) : IDomainEventHandler<GuestRegistered>, IDomainEventHandler<UnconfirmedAccountDeleted>
{
    public Task HandleAsync(GuestRegistered domainEvent, CancellationToken cancellationToken)
    {
        db.Guests.Add(new Guest
        {
            UserId = domainEvent.UserId,
            LastName = domainEvent.LastName,
            FirstName = domainEvent.FirstName,
            Phone = Text.OrNull(domainEvent.Phone) is { } phone ? GuestContacts.NormalizePhone(phone) : null,
            Email = GuestContacts.NormalizeEmail(domainEvent.Email),
            PersonalDataConsentAtUtc = domainEvent.OccurredAtUtc,
            CreatedAtUtc = domainEvent.OccurredAtUtc,
        });
        return Task.CompletedTask;
    }

    public async Task HandleAsync(UnconfirmedAccountDeleted domainEvent, CancellationToken cancellationToken)
    {
        var profile = await db.Guests.SingleOrDefaultAsync(g => g.UserId == domainEvent.UserId, cancellationToken);
        if (profile is null)
        {
            return;
        }

        if (domainEvent.KeepGuestProfile)
        {
            profile.UserId = null;
        }
        else
        {
            db.Guests.Remove(profile);
        }
    }
}
