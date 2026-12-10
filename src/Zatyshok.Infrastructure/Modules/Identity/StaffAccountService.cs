using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>What the administrator sets for a staff member (UC-10): the name, the role and the scope.</summary>
/// <param name="RoleCode">A staff role (<see cref="Role.Code"/>).</param>
/// <param name="HotelId">The hotel of the scope, or null for the whole network (FR-02).</param>
public sealed record StaffAccountData(string FullName, string RoleCode, Guid? HotelId);

/// <summary>Filters of the list of staff accounts; null means "any".</summary>
/// <param name="Search">The start of the email or of the full name, ignoring case.</param>
public sealed record StaffAccountFilter(string? RoleCode, Guid? HotelId, UserStatus? Status, string? Search);

/// <summary>
/// Staff accounts in the hands of the administrator (FR-03, UC-10): creation with a temporary password sent by email,
/// changes of the name, the role and the hotel, blocking and unblocking, and the reset of the password. Accounts are
/// never deleted, only blocked, so the audit log keeps the names of their actions. A blocked user cannot sign in, and
/// the access tokens of the ended sessions stop working at once; a new role or hotel comes with the next renewal.
/// </summary>
public class StaffAccountService(
    ZatyshokDbContext db,
    PasswordHasher hasher,
    AuthService auth,
    IRoomCatalog catalog,
    ICurrentUser currentUser,
    IAuditTrail audit,
    TimeProvider clock,
    ILogger<StaffAccountService> logger)
{
    public Task<PagedList<User>> ListAsync(StaffAccountFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.Users.AsNoTracking().Include(u => u.Role).Where(u => u.Role.IsStaff);

        if (!string.IsNullOrWhiteSpace(filter.RoleCode))
        {
            query = query.Where(u => u.Role.Code == filter.RoleCode);
        }

        if (filter.HotelId is { } hotelId)
        {
            query = query.Where(u => u.HotelId == hotelId);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(u => u.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim().ToLowerInvariant();
            query = query.Where(u => u.Email.StartsWith(search) || u.FullName!.ToLower().StartsWith(search));
        }

        return query.OrderBy(u => u.FullName).ThenBy(u => u.Email).ToPagedListAsync(page, cancellationToken);
    }

    /// <summary>The staff roles for the form of an account (table 4.1), the network roles first.</summary>
    public async Task<IReadOnlyList<Role>> GetStaffRolesAsync(CancellationToken cancellationToken)
        => await db.Roles.AsNoTracking().Where(r => r.IsStaff).OrderBy(r => r.IsHotelBound).ThenBy(r => r.Name).ToListAsync(cancellationToken);

    public async Task<User> GetAsync(Guid id, CancellationToken cancellationToken)
        => await db.Users.AsNoTracking().Include(u => u.Role).SingleOrDefaultAsync(u => u.Id == id && u.Role.IsStaff, cancellationToken)
            ?? throw NotFound();

    /// <summary>
    /// A new active account with a temporary password (UC-10): the password goes only to the letter, which
    /// Notifications queues in the same transaction; the user changes it at the first login.
    /// </summary>
    public async Task<User> CreateAsync(string email, StaffAccountData data, CancellationToken cancellationToken)
    {
        var role = await CheckAsync(data, cancellationToken);
        var normalized = User.NormalizeEmail(email);
        if (await db.Users.AnyAsync(u => u.Email == normalized, cancellationToken))
        {
            throw EmailTaken();
        }

        var now = Now();
        var temporary = SecretTokens.NewTemporaryPassword();
        var hash = hasher.Hash(temporary);
        var user = User.CreateStaff(normalized, hash, data.FullName, role.Id, data.HotelId, now);
        user.Role = role;
        user.SetTemporaryPassword(hash, temporary, isNewAccount: true, now);
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation("IX_Users_Email"))
        {
            throw EmailTaken();
        }

        logger.LogInformation("Staff account {UserId} created with role {Role}.", user.Id, role.Code);
        return user;
    }

    /// <summary>Changes the name, the role and the hotel (UC-10). The administrator does not change the own role or hotel.</summary>
    public async Task<User> UpdateAsync(Guid id, StaffAccountData data, CancellationToken cancellationToken)
    {
        var role = await CheckAsync(data, cancellationToken);
        var user = await FindAsync(id, cancellationToken);
        if (user.Id == currentUser.UserId && (user.RoleId != role.Id || user.HotelId != data.HotelId))
        {
            throw new DomainException("Власні роль і готель змінює інший адміністратор.");
        }

        user.FullName = data.FullName.Trim();
        user.RoleId = role.Id;
        user.Role = role;
        user.HotelId = data.HotelId;
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Staff account {UserId} updated: role {Role}, hotel {HotelId}.", user.Id, role.Code, user.HotelId);
        return user;
    }

    /// <summary>Active → Blocked (FR-03), e.g. on dismissal: every session of the user ends.</summary>
    public async Task<User> BlockAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id, cancellationToken);
        if (user.Id == currentUser.UserId)
        {
            throw new DomainException("Власний обліковий запис заблокувати не можна.");
        }

        user.Block();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await auth.RevokeAllSessionsAsync(user.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Staff account {UserId} blocked; its sessions ended.", user.Id);
        return user;
    }

    /// <summary>Blocked → Active (FR-03); a lockout after failed logins is cleared too.</summary>
    public async Task<User> UnblockAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id, cancellationToken);
        user.Unblock();
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Staff account {UserId} unblocked.", user.Id);
        return user;
    }

    /// <summary>
    /// A new temporary password by the administrator (UC-10, UC-03 A2): it comes by email, every session ends, and
    /// the user changes it at the next login. The audit log names the administrator.
    /// </summary>
    public async Task<User> ResetPasswordAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id, cancellationToken);
        if (user.Status != UserStatus.Active)
        {
            throw new DomainException("Обліковий запис заблоковано: спершу розблокуйте його.");
        }

        var now = Now();
        var temporary = SecretTokens.NewTemporaryPassword();
        user.SetTemporaryPassword(hasher.Hash(temporary), temporary, isNewAccount: false, now);
        audit.Add(new AuditRecord(AuditAction.PasswordChange, nameof(User), user.Id, currentUser.UserId, currentUser.FullName, user.HotelId), now);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await auth.RevokeAllSessionsAsync(user.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Password of staff account {UserId} reset by the administrator; its sessions ended.", user.Id);
        return user;
    }

    /// <summary>
    /// The role is a staff one and the scope fits it: a hotel-bound role needs a hotel (UC-10 A1), and the hotel
    /// exists. A network role may be given one hotel too, as the administrator chooses the scope (UC-10).
    /// </summary>
    private async Task<Role> CheckAsync(StaffAccountData data, CancellationToken cancellationToken)
    {
        // Tracked, so that the account read later in the request refers to this same instance.
        var role = await db.Roles.AsTracking().SingleOrDefaultAsync(r => r.Code == data.RoleCode && r.IsStaff, cancellationToken)
            ?? throw new InvalidRequestException("Role", "Оберіть роль персоналу.");

        if (data.HotelId is null)
        {
            if (role.IsHotelBound)
            {
                throw new InvalidRequestException(
                    "HotelId", $"Роль «{role.Name}» працює в одному готелі: оберіть готель замість області «вся мережа».");
            }

            return role;
        }

        if (await catalog.FindHotelAsync(data.HotelId.Value, cancellationToken) is null)
        {
            throw new InvalidRequestException("HotelId", "Готель не знайдено.");
        }

        return role;
    }

    private async Task<User> FindAsync(Guid id, CancellationToken cancellationToken)
        => await db.Users.AsTracking().Include(u => u.Role).SingleOrDefaultAsync(u => u.Id == id && u.Role.IsStaff, cancellationToken)
            ?? throw NotFound();

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static DomainException EmailTaken() => new("Обліковий запис з такою електронною поштою вже існує.");

    private static NotFoundException NotFound() => new("Обліковий запис співробітника не знайдено.");
}
