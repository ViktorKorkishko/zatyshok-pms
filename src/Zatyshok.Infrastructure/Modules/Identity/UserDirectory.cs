using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Identity;

/// <summary>The staff for other modules (<see cref="IUserDirectory"/>, table 9.6).</summary>
internal sealed class UserDirectory(ZatyshokDbContext db) : IUserDirectory
{
    public async Task<IReadOnlyList<StaffMember>> GetStaffAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToArray();
        return await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.Role.IsStaff)
            .Select(u => new StaffMember(u.Id, u.FullName ?? u.Email, u.Role.Code, u.HotelId, u.Status == UserStatus.Active, u.Email))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<StaffMember>> GetHotelStaffAsync(Guid hotelId, string roleCode, CancellationToken cancellationToken)
        => await db.Users.AsNoTracking()
            .Where(u => u.HotelId == hotelId && u.Role.Code == roleCode && u.Status == UserStatus.Active)
            .OrderBy(u => u.FullName)
            .Select(u => new StaffMember(u.Id, u.FullName ?? u.Email, u.Role.Code, u.HotelId, true, u.Email))
            .ToListAsync(cancellationToken);
}
