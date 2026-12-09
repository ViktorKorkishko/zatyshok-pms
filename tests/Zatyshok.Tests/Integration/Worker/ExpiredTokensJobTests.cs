using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Tests.Integration.Worker;

/// <summary>
/// Tokens that can no longer be used are deleted: every token of an ended session (signed out, or no activity until
/// its token expired) and the used or expired links from letters. A live session keeps its revoked tokens too, so a
/// copied one is still recognised.
/// </summary>
[Trait("Category", "Integration")]
public class ExpiredTokensJobTests(WorkerFixture worker) : IClassFixture<WorkerFixture>
{
    [Fact]
    public async Task TokensOfEndedSessionsAreDeletedAndLiveSessionsKeepTheirChain()
    {
        var user = await CreateUserAsync();
        var now = DateTime.UtcNow;
        var liveSession = Guid.NewGuid();
        var exchanged = await AddRefreshTokenAsync(user, liveSession, expiresAt: now.AddMinutes(20), revokedAt: now.AddMinutes(-10));
        var current = await AddRefreshTokenAsync(user, liveSession, expiresAt: now.AddMinutes(25));
        var signedOutSession = Guid.NewGuid();
        var signedOut1 = await AddRefreshTokenAsync(user, signedOutSession, expiresAt: now.AddMinutes(20), revokedAt: now.AddMinutes(-15));
        var signedOut2 = await AddRefreshTokenAsync(user, signedOutSession, expiresAt: now.AddMinutes(25), revokedAt: now.AddMinutes(-5));
        var idle = await AddRefreshTokenAsync(user, Guid.NewGuid(), expiresAt: now.AddMinutes(-1));

        await RunAsync();

        await using var db = worker.CreateDbContext();
        var left = await db.RefreshTokens.Where(t => t.UserId == user.Id).Select(t => t.Id).ToListAsync();
        Assert.Equal(new[] { exchanged, current }.Order(), left.Order());
        Assert.DoesNotContain(signedOut1, left);
        Assert.DoesNotContain(signedOut2, left);
        Assert.DoesNotContain(idle, left);
    }

    [Fact]
    public async Task UsedAndExpiredLinksAreDeleted()
    {
        var user = await CreateUserAsync();
        var now = DateTime.UtcNow;
        var used = await AddLinkAsync(user, expiresAt: now.AddMinutes(30), usedAt: now.AddMinutes(-20));
        var expired = await AddLinkAsync(user, expiresAt: now.AddMinutes(-1));
        var valid = await AddLinkAsync(user, expiresAt: now.AddMinutes(30));

        await RunAsync();

        await using var db = worker.CreateDbContext();
        var left = await db.AccountTokens.Where(t => t.UserId == user.Id).Select(t => t.Id).ToListAsync();
        Assert.Equal([valid], left);
        Assert.DoesNotContain(used, left);
        Assert.DoesNotContain(expired, left);
    }

    private async Task RunAsync()
        => await worker.RunAsync(s => s.GetRequiredService<ExpiredTokensJob>().RunAsync(CancellationToken.None));

    private async Task<User> CreateUserAsync()
    {
        await using var db = worker.CreateDbContext();
        var roleId = await db.Roles.Where(r => r.Code == RoleCodes.Guest).Select(r => r.Id).SingleAsync();
        var user = User.RegisterGuest($"guest.{TestData.Unique()}@example.com", "!test", roleId, DateTime.UtcNow.AddDays(-1));
        user.ConfirmEmail();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<Guid> AddRefreshTokenAsync(User user, Guid sessionId, DateTime expiresAt, DateTime? revokedAt = null)
    {
        await using var db = worker.CreateDbContext();
        var token = new RefreshToken
        {
            UserId = user.Id,
            SessionId = sessionId,
            TokenHash = "hash-" + TestData.Unique(),
            CreatedAtUtc = expiresAt.AddMinutes(-30),
            ExpiresAtUtc = expiresAt,
            SessionExpiresAtUtc = expiresAt.AddHours(10),
            RevokedAtUtc = revokedAt,
        };
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }

    private async Task<Guid> AddLinkAsync(User user, DateTime expiresAt, DateTime? usedAt = null)
    {
        await using var db = worker.CreateDbContext();
        var token = new AccountToken
        {
            UserId = user.Id,
            Purpose = AccountTokenPurpose.PasswordReset,
            TokenHash = "hash-" + TestData.Unique(),
            CreatedAtUtc = expiresAt.AddHours(-1),
            ExpiresAtUtc = expiresAt,
            UsedAtUtc = usedAt,
        };
        db.AccountTokens.Add(token);
        await db.SaveChangesAsync();
        return token.Id;
    }
}
