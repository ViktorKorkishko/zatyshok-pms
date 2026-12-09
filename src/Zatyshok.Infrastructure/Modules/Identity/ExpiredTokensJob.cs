using Microsoft.EntityFrameworkCore;
using Zatyshok.Infrastructure.Persistence;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>
/// Deletes the tokens that can no longer be used, so that the identity tables do not grow with every sign-in and
/// every rotation: the refresh tokens of ended sessions (no token of the session is both unrevoked and unexpired)
/// and the used or expired links from letters. A deleted token is answered as a used one was: the session has ended,
/// the link is invalid. A revoked token of a live session stays, so its reuse still ends the session (NFR-07).
/// </summary>
internal sealed class ExpiredTokensJob(ZatyshokDbContext db, TimeProvider time) : IScheduledJob
{
    public const string Name = "expired-tokens";

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var refreshTokens = await db.RefreshTokens
            .Where(t => !db.RefreshTokens.Any(s => s.SessionId == t.SessionId && s.RevokedAtUtc == null && s.ExpiresAtUtc > now))
            .ExecuteDeleteAsync(cancellationToken);
        var links = await db.AccountTokens
            .Where(t => t.UsedAtUtc != null || t.ExpiresAtUtc <= now)
            .ExecuteDeleteAsync(cancellationToken);
        return refreshTokens + links;
    }
}
