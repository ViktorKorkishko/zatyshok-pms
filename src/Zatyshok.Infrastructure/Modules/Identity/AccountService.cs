using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>What a guest enters to register on the portal (UC-01 step 2); the API has checked the formats and the consent.</summary>
public sealed record GuestRegistration(string Email, string Password, string LastName, string FirstName, string? Phone);

/// <summary>A registration waiting for the confirmation of the email.</summary>
public sealed record PendingRegistration(Guid UserId, string Email, DateTime ConfirmationExpiresAtUtc);

/// <summary>
/// The account of the user itself (FR-01): the registration of a guest with the confirmation of the email (UC-01),
/// the reset of a forgotten password (UC-03) and the change of the password, including the temporary one
/// (UC-10). The letters with the links are queued by Notifications from the events of <see cref="User"/>, in the
/// same transaction; the links carry one-time tokens, of which the database keeps only the hash (12.8.5).
/// </summary>
public class AccountService(
    ZatyshokDbContext db,
    PasswordHasher hasher,
    AuthService auth,
    TimeProvider clock,
    IAuditTrail audit,
    ILogger<AccountService> logger)
{
    /// <summary>How long the confirmation link is valid (UC-01 A2).</summary>
    public static readonly TimeSpan EmailConfirmationLifetime = TimeSpan.FromHours(24);

    /// <summary>How long the password reset link is valid (UC-03 step 2).</summary>
    public static readonly TimeSpan PasswordResetLifetime = TimeSpan.FromHours(1);

    public const string EmailTaken = "Ця електронна пошта вже зареєстрована. Увійдіть або відновіть пароль.";

    /// <summary>
    /// A new guest account in the state «не підтверджений» with its profile (UC-01 step 3). A registered email gets
    /// 409 (UC-01 A1); this tells that the address is registered, which the use case accepts for the registration.
    /// </summary>
    public async Task<PendingRegistration> RegisterGuestAsync(GuestRegistration registration, CancellationToken cancellationToken)
    {
        var now = Now();
        var email = User.NormalizeEmail(registration.Email);
        if (await db.Users.AnyAsync(u => u.Email == email, cancellationToken))
        {
            throw new DomainException(EmailTaken);
        }

        var roleId = await db.Roles.Where(r => r.Code == RoleCodes.Guest).Select(r => r.Id).SingleAsync(cancellationToken);
        var user = User.RegisterGuest(email, hasher.Hash(registration.Password), roleId, now);
        db.Users.Add(user);

        var expires = now + EmailConfirmationLifetime;
        var token = AddToken(user, AccountTokenPurpose.EmailConfirmation, expires, now);
        user.AnnounceRegistration(registration.LastName.Trim(), registration.FirstName.Trim(), registration.Phone, token, now);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation("IX_Users_Email"))
        {
            // The same email registered by a parallel request between the check and the save.
            throw new DomainException(EmailTaken);
        }

        logger.LogInformation("Guest account {UserId} registered, waiting for the email confirmation.", user.Id);
        return new PendingRegistration(user.Id, user.Email, expires);
    }

    /// <summary>
    /// The guest followed the link from the letter (UC-01 step 4): the account becomes active and the guest is
    /// signed in at once, as the use case opens the personal page.
    /// </summary>
    public async Task<SignInSession> ConfirmEmailAsync(string token, CancellationToken cancellationToken)
    {
        var now = Now();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await UseTokenAsync(token, AccountTokenPurpose.EmailConfirmation, now, cancellationToken)
            ?? throw new InvalidRequestException(
                "Token", "Посилання для підтвердження недійсне, прострочене або вже використане. Якщо пошту вже підтверджено, увійдіть.");

        user.ConfirmEmail();
        user.RegisterSuccessfulLogin(now);
        var session = auth.StartSession(user, now);
        Audit(user, AuditAction.Login, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("User {UserId} confirmed the email.", user.Id);
        return session;
    }

    /// <summary>
    /// Queues a letter with a reset link if the email belongs to an account that can sign in (UC-03 step 2). The
    /// caller answers the same whatever happens here, so that nobody learns which emails are registered. An earlier
    /// link of the user stops working: only the last letter counts.
    /// </summary>
    public async Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken)
    {
        var now = Now();
        var normalized = User.NormalizeEmail(email);
        var user = await db.Users.AsTracking()
            .Include(u => u.Role)
            .SingleOrDefaultAsync(u => u.Email == normalized, cancellationToken);

        // A blocked account is restored only by the administrator (UC-02 A2), so it gets no letter.
        if (user is null || user.Status == UserStatus.Blocked)
        {
            logger.LogInformation("Password reset requested for an email without an account that can sign in.");
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await RetireTokensAsync(user, AccountTokenPurpose.PasswordReset, now, cancellationToken);
        var token = AddToken(user, AccountTokenPurpose.PasswordReset, now + PasswordResetLifetime, now);
        user.AnnouncePasswordReset(token, user.Role.IsStaff, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Password reset link queued for user {UserId}.", user.Id);
    }

    /// <summary>
    /// Sets the new password from the reset link (UC-03 step 3): the link works once, every session of the user ends,
    /// and the change goes to the audit log. A guest who has not confirmed the email confirms it this way too: the
    /// link came to the same mailbox.
    /// </summary>
    public async Task ResetPasswordAsync(string token, string newPassword, CancellationToken cancellationToken)
    {
        var now = Now();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await UseTokenAsync(token, AccountTokenPurpose.PasswordReset, now, cancellationToken)
            ?? throw new InvalidRequestException(
                "Token", "Посилання для відновлення пароля недійсне, прострочене або вже використане. Запросіть новий лист.");

        if (user.Status == UserStatus.Blocked)
        {
            throw new DomainException("Обліковий запис заблоковано. Зверніться до адміністратора мережі.");
        }

        CheckPolicy(newPassword, user, "NewPassword");
        user.ChangePassword(hasher.Hash(newPassword));
        if (user.Status == UserStatus.PendingConfirmation)
        {
            user.ConfirmEmail();
            await RetireTokensAsync(user, AccountTokenPurpose.EmailConfirmation, now, cancellationToken);
        }

        Audit(user, AuditAction.PasswordChange, now);
        await db.SaveChangesAsync(cancellationToken);
        await auth.RevokeAllSessionsAsync(user.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("User {UserId} reset the password; all sessions ended.", user.Id);
    }

    /// <summary>
    /// The signed-in user changes the password, a temporary one included (UC-10 first login). Every session of the
    /// user ends, and a new one starts for this client, so the user stays signed in with a token without the
    /// temporary password mark.
    /// </summary>
    public async Task<SignInSession> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        var now = Now();
        var user = await db.Users.AsTracking()
            .Include(u => u.Role)
            .SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || user.Status != UserStatus.Active)
        {
            throw new UnauthenticatedException(AuthService.SessionEnded);
        }

        if (hasher.Verify(user.PasswordHash, currentPassword) == PasswordVerification.Failed)
        {
            throw new InvalidRequestException("CurrentPassword", "Поточний пароль неправильний.");
        }

        CheckPolicy(newPassword, user, "NewPassword");
        if (newPassword == currentPassword)
        {
            throw new InvalidRequestException("NewPassword", "Новий пароль має відрізнятися від поточного.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        user.ChangePassword(hasher.Hash(newPassword));
        Audit(user, AuditAction.PasswordChange, now);
        await auth.RevokeAllSessionsAsync(user.Id, cancellationToken);
        var session = auth.StartSession(user, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("User {UserId} changed the password; other sessions ended.", user.Id);
        return session;
    }

    // The token goes into the letter, the hash into the database (12.8.5).
    private string AddToken(User user, AccountTokenPurpose purpose, DateTime expiresAtUtc, DateTime now)
    {
        var token = SecretTokens.New();
        db.AccountTokens.Add(new AccountToken
        {
            UserId = user.Id,
            Purpose = purpose,
            TokenHash = SecretTokens.Hash(token),
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAtUtc,
        });
        return token;
    }

    // Unused links of the purpose stop working.
    private Task RetireTokensAsync(User user, AccountTokenPurpose purpose, DateTime now, CancellationToken cancellationToken)
        => db.AccountTokens
            .Where(t => t.UserId == user.Id && t.Purpose == purpose && t.UsedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);

    /// <summary>
    /// Marks a valid token as used and returns its user, or null for an unknown, used or expired one (UC-03 A1). The
    /// update is conditional, so of two requests with the same link only one gets through.
    /// </summary>
    private async Task<User?> UseTokenAsync(string token, AccountTokenPurpose purpose, DateTime now, CancellationToken cancellationToken)
    {
        var hash = SecretTokens.Hash(token);
        var userId = await db.AccountTokens
            .Where(t => t.TokenHash == hash && t.Purpose == purpose)
            .Select(t => (Guid?)t.UserId)
            .SingleOrDefaultAsync(cancellationToken);
        if (userId is null)
        {
            return null;
        }

        var used = await db.AccountTokens
            .Where(t => t.TokenHash == hash && t.UsedAtUtc == null && t.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);
        if (used == 0)
        {
            return null;
        }

        return await db.Users.AsTracking()
            .Include(u => u.Role)
            .SingleAsync(u => u.Id == userId, cancellationToken);
    }

    private static void CheckPolicy(string password, User user, string field)
    {
        if (PasswordPolicy.Check(password, user.Role.IsStaff) is { } message)
        {
            throw new InvalidRequestException(field, message);
        }
    }

    private void Audit(User user, AuditAction action, DateTime now)
        => audit.Add(new AuditRecord(action, nameof(User), user.Id, user.Id, user.FullName, user.HotelId), now);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
