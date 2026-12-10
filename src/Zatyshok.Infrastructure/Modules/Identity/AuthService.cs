using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>The signed-in user as the access token describes it (FR-02): the role and the hotel scope.</summary>
/// <param name="HotelId">The only hotel of a hotel-bound role, or null for the whole network.</param>
/// <param name="MustChangePassword">A temporary password (UC-10): until it is changed only the password change is allowed.</param>
public sealed record SignedInUser(
    Guid UserId,
    string Email,
    string RoleCode,
    bool IsStaff,
    Guid? HotelId,
    string? FullName,
    bool MustChangePassword,
    Guid SessionId);

/// <summary>A new or renewed session: the user and the refresh token, which the client keeps until it renews the session.</summary>
public sealed record SignInSession(SignedInUser User, string RefreshToken, DateTime RefreshTokenExpiresAtUtc);

/// <summary>
/// Sign-in of guests and staff (FR-01, UC-02, NFR-07): the password check with the lockout after 5 failures in a
/// row, sessions of rotating refresh tokens and their end. Logins, failed logins and lockouts go to the audit log
/// (FR-04). Messages do not tell whether an email is registered (UC-02 A1): an unknown email and a wrong password
/// get the same answer after the same time.
/// </summary>
public class AuthService(
    ZatyshokDbContext db,
    PasswordHasher hasher,
    TimeProvider clock,
    IAuditTrail audit,
    ILogger<AuthService> logger) : ISessionCheck
{
    public const string WrongCredentials = "Неправильна електронна пошта або пароль.";

    public const string SessionEnded = "Сесія завершилася. Увійдіть знову.";

    public async Task<SignInSession> SignInAsync(string email, string password, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var normalized = email.Trim().ToLowerInvariant();
        var user = await db.Users.AsTracking()
            .Include(u => u.Role)
            .SingleOrDefaultAsync(u => u.Email == normalized, cancellationToken);

        if (user is null)
        {
            hasher.VerifyWithoutUser(password);
            await FailAsync(null, AuditAction.LoginFailed, now, cancellationToken);
            throw new UnauthenticatedException(WrongCredentials);
        }

        // A locked account is not checked at all: the lockout is there to stop guessing (UC-02 A1).
        if (user.IsLockedOut(now))
        {
            await FailAsync(user, AuditAction.LoginFailed, now, cancellationToken);
            throw new UnauthenticatedException(LockedOut(user, now));
        }

        var check = hasher.Verify(user.PasswordHash, password);
        if (check == PasswordVerification.Failed)
        {
            // Only an active account counts failures: the others cannot sign in anyway (table 12.28).
            if (user.Status == UserStatus.Active)
            {
                user.RegisterFailedLogin(now);
            }

            Audit(user, AuditAction.LoginFailed, now, byUser: false);
            if (user.IsLockedOut(now))
            {
                Audit(user, AuditAction.Lockout, now, byUser: false);
                logger.LogWarning("User {UserId} locked out after {Attempts} failed logins.", user.Id, User.MaxFailedLoginAttempts);
            }

            await db.SaveChangesAsync(cancellationToken);
            throw new UnauthenticatedException(user.IsLockedOut(now) ? LockedOut(user, now) : WrongCredentials);
        }

        // The password is right, so the state may be told (UC-01 step 4, UC-02 A2).
        if (user.Status == UserStatus.PendingConfirmation)
        {
            await FailAsync(user, AuditAction.LoginFailed, now, cancellationToken);
            throw new UnauthenticatedException("Спершу підтвердьте електронну пошту за посиланням з листа.");
        }

        if (user.Status == UserStatus.Blocked)
        {
            await FailAsync(user, AuditAction.LoginFailed, now, cancellationToken);
            throw new UnauthenticatedException("Обліковий запис заблоковано. Зверніться до адміністратора мережі.");
        }

        if (check == PasswordVerification.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.Hash(password);
        }

        user.RegisterSuccessfulLogin(now);
        var sessionId = Guid.NewGuid();
        var (session, _) = Issue(user, sessionId, SessionRules.SessionEnd(user.Role.IsStaff, now), now);
        Audit(user, AuditAction.Login, now, byUser: true);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User {UserId} signed in, session {SessionId}.", user.Id, sessionId);
        return session;
    }

    /// <summary>
    /// Exchanges a refresh token for a new one of the same session (rotation, NFR-07). A token that was exchanged
    /// already and comes again was copied by someone: the whole session ends, for the thief and the user alike.
    /// </summary>
    public async Task<SignInSession> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = SecretTokens.Hash(refreshToken);
        var stored = await db.RefreshTokens.AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken)
            ?? throw new UnauthenticatedException(SessionEnded);

        if (stored.RevokedAtUtc is not null)
        {
            await RevokeSessionAsync(stored.SessionId, now, cancellationToken);
            logger.LogWarning("Reused refresh token of session {SessionId}: the session is ended.", stored.SessionId);
            throw new UnauthenticatedException(SessionEnded);
        }

        if (stored.ExpiresAtUtc <= now || stored.SessionExpiresAtUtc <= now)
        {
            throw new UnauthenticatedException(SessionEnded);
        }

        var user = await db.Users.AsTracking()
            .Include(u => u.Role)
            .SingleAsync(u => u.Id == stored.UserId, cancellationToken);
        if (user.Status != UserStatus.Active)
        {
            await RevokeSessionAsync(stored.SessionId, now, cancellationToken);
            throw new UnauthenticatedException(SessionEnded);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (session, newTokenId) = Issue(user, stored.SessionId, stored.SessionExpiresAtUtc, now);

        // Conditional, so that of two simultaneous requests with the same token only one gets a new token; the
        // other one is not a theft, so it only gets 401, and the session goes on with the winner's token.
        var exchanged = await db.RefreshTokens
            .Where(t => t.Id == stored.Id && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAtUtc, now).SetProperty(t => t.ReplacedByTokenId, newTokenId),
                cancellationToken);
        if (exchanged == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            throw new UnauthenticatedException(SessionEnded);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return session;
    }

    /// <inheritdoc cref="ISessionCheck.IsActiveAsync"/>
    public Task<bool> IsActiveAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return db.RefreshTokens.AnyAsync(
            t => t.SessionId == sessionId && t.RevokedAtUtc == null && t.SessionExpiresAtUtc > now, cancellationToken);
    }

    /// <summary>Ends the session of the token (logout). An unknown or ended token is not an error.</summary>
    public async Task SignOutAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var hash = SecretTokens.Hash(refreshToken);
        var sessionId = await db.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Select(t => (Guid?)t.SessionId)
            .SingleOrDefaultAsync(cancellationToken);
        if (sessionId is { } id)
        {
            await RevokeSessionAsync(id, clock.GetUtcNow().UtcDateTime, cancellationToken);
        }
    }

    /// <summary>Ends every session of the user: after a password change (UC-03 step 3) or blocking (FR-03).</summary>
    public Task RevokeAllSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
    }

    /// <summary>
    /// A new session of a user who has just proved who they are in another way than the login form: by the link
    /// from the email (UC-01 step 4) or by changing the password (UC-10). The caller saves it with its change.
    /// </summary>
    internal SignInSession StartSession(User user, DateTime now)
        => Issue(user, Guid.NewGuid(), SessionRules.SessionEnd(user.Role.IsStaff, now), now).Session;

    private Task RevokeSessionAsync(Guid sessionId, DateTime now, CancellationToken cancellationToken)
        => db.RefreshTokens
            .Where(t => t.SessionId == sessionId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);

    private (SignInSession Session, Guid TokenId) Issue(User user, Guid sessionId, DateTime sessionEnd, DateTime now)
    {
        var token = SecretTokens.New();
        var expires = SessionRules.TokenEnd(user.Role.IsStaff, now, sessionEnd);
        var stored = new RefreshToken
        {
            UserId = user.Id,
            SessionId = sessionId,
            TokenHash = SecretTokens.Hash(token),
            CreatedAtUtc = now,
            ExpiresAtUtc = expires,
            SessionExpiresAtUtc = sessionEnd,
        };
        db.RefreshTokens.Add(stored);

        var signedIn = new SignedInUser(
            user.Id, user.Email, user.Role.Code, user.Role.IsStaff, user.HotelId, user.FullName, user.MustChangePassword, sessionId);
        return (new SignInSession(signedIn, token, expires), stored.Id);
    }

    private async Task FailAsync(User? user, AuditAction action, DateTime now, CancellationToken cancellationToken)
    {
        Audit(user, action, now, byUser: false);
        await db.SaveChangesAsync(cancellationToken);
    }

    // The entry names the account; the author is the user only for a successful login: a failed one may be anyone.
    private void Audit(User? user, AuditAction action, DateTime now, bool byUser)
        => audit.Add(
            new AuditRecord(
                action,
                nameof(User),
                user?.Id,
                byUser ? user?.Id : null,
                byUser ? user?.FullName : null,
                user?.HotelId),
            now);

    private static string LockedOut(User user, DateTime now)
    {
        var minutes = (int)Math.Ceiling((user.LockoutEndUtc!.Value - now).TotalMinutes);
        return $"Після {User.MaxFailedLoginAttempts} невдалих спроб вхід тимчасово заблоковано. Спробуйте через {minutes} хв.";
    }
}
