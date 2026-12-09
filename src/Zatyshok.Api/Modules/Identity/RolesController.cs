using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Api.Modules.Identity;

/// <summary>Ролі персоналу (таблиця 4.1) для форми облікового запису співробітника (UC-10).</summary>
[ApiController]
[Route("api/v1/roles")]
public class RolesController(StaffAccountService accounts) : ControllerBase
{
    /// <summary>Ролі персоналу.</summary>
    /// <remarks>Спершу ролі всієї мережі, далі ролі, прив'язані до готелю; роль гостя не входить.</remarks>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Ролі.</response>
    [HttpGet]
    [AllowedRoles(Roles.Administrator)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<RoleResponse>> List(CancellationToken cancellationToken)
        => (await accounts.GetStaffRolesAsync(cancellationToken)).Select(RoleResponse.From).ToList();
}
