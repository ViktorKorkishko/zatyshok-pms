namespace Zatyshok.Domain.Modules.Identity.Contracts;

/// <summary>A staff member as other modules see it: whom a cleaning task may be assigned to (FR-28).</summary>
/// <param name="RoleCode">The code of the role (<see cref="RoleCodes"/>).</param>
/// <param name="HotelId">The only hotel of a hotel-bound role; null for the whole network.</param>
/// <param name="IsActive">The account may sign in: not blocked (FR-03).</param>
/// <param name="Email">The login, where the letters to the staff member go (e.g. the warning of UC-16 A2).</param>
public sealed record StaffMember(Guid Id, string FullName, string RoleCode, Guid? HotelId, bool IsActive, string Email);

/// <summary>
/// Public contract of the module «Ідентифікація та доступ» (table 9.6): the staff for other modules, which may not
/// read the identity.* tables themselves (9.4.1, rule 1). Housekeeping uses it to assign a task to a housekeeper of
/// the hotel (FR-28) and to show the assignee's name; Notifications, to write to the managers of a hotel.
/// </summary>
public interface IUserDirectory
{
    /// <summary>The staff members of the given ids that exist, in any order; guest accounts are not among them.</summary>
    Task<IReadOnlyList<StaffMember>> GetStaffAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>The active staff members of the hotel with the role, by name (e.g. the housekeepers to assign a task to).</summary>
    Task<IReadOnlyList<StaffMember>> GetHotelStaffAsync(Guid hotelId, string roleCode, CancellationToken cancellationToken);
}
