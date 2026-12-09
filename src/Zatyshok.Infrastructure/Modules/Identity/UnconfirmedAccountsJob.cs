using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Infrastructure.Persistence;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>
/// Deletes the guest accounts whose email was not confirmed in 24 hours (UC-01 A2, table 12.13), so the guest may
/// register again with the same email. The confirmation link expires at the same moment (AccountService). Each
/// account has a transaction of its own; its tokens go with it (ON DELETE CASCADE).
/// </summary>
internal sealed class UnconfirmedAccountsJob(ZatyshokDbContext db, TimeProvider time, ILogger<UnconfirmedAccountsJob> logger)
    : IScheduledJob
{
    public const string Name = "unconfirmed-accounts";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var registeredBefore = now - AccountService.EmailConfirmationLifetime;
        var expired = await db.Users.AsNoTracking()
            .Where(u => u.Status == UserStatus.PendingConfirmation && u.CreatedAtUtc <= registeredBefore)
            .OrderBy(u => u.CreatedAtUtc)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

        var deleted = 0;
        foreach (var userId in expired)
        {
            try
            {
                if (await DeleteAsync(userId, registeredBefore, now, cancellationToken))
                {
                    deleted++;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Unconfirmed account {UserId} was not deleted; the next pass will try again.", userId);
            }
        }

        return deleted;
    }

    private async Task<bool> DeleteAsync(Guid userId, DateTime registeredBefore, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            return await DeleteAsync(userId, registeredBefore, now, keepGuestProfile: false, cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsForeignKeyViolation())
        {
            // An operator has already booked for the profile of the registration (UC-05): the bookings keep their
            // guest, so the profile stays, without the account.
            return await DeleteAsync(userId, registeredBefore, now, keepGuestProfile: true, cancellationToken);
        }
    }

    private Task<bool> DeleteAsync(Guid userId, DateTime registeredBefore, DateTime now, bool keepGuestProfile, CancellationToken cancellationToken)
        => db.ExecuteInTransactionAsync(
            async ct =>
            {
                // The guest may have confirmed the email since the list was read.
                var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct);
                if (user is not { Status: UserStatus.PendingConfirmation } || user.CreatedAtUtc > registeredBefore)
                {
                    return false;
                }

                user.AnnounceUnconfirmedDeletion(keepGuestProfile, now);
                db.Users.Remove(user);
                await db.SaveChangesAsync(ct);
                logger.LogInformation(
                    "Unconfirmed account {UserId} deleted{Profile}.", userId, keepGuestProfile ? ", its guest profile kept" : string.Empty);
                return true;
            },
            ct => db.Users.AllAsync(u => u.Id != userId, ct),
            cancellationToken);
}
