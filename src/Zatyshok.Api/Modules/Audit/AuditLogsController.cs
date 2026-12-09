using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Audit;

namespace Zatyshok.Api.Modules.Audit;

/// <summary>
/// Журнал аудиту (FR-04, UC-19): хто, коли і що змінив у бронюваннях, номерах і облікових записах, а також входи,
/// невдалі входи, тимчасові блокування і зміни пароля. Записи лише читаються: змінити чи видалити їх не можна
/// (NFR-10).
/// </summary>
[ApiController]
[Route("api/v1/audit-logs")]
public class AuditLogsController(AuditLogService auditLog) : ControllerBase
{
    /// <summary>Записи журналу аудиту.</summary>
    /// <remarks>
    /// Адміністратор бачить усю мережу, менеджер готелю — лише записи свого готелю. Записи впорядковано від
    /// новіших до старіших. Наприклад, хто перевів номер у стан «на ремонті»: `entityType=Room`, `entityId=…`,
    /// `action=StatusChange`.
    /// </remarks>
    /// <param name="query">Фільтри і сторінка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сторінка записів.</response>
    /// <response code="400">Некоректні фільтри або параметри сторінки.</response>
    /// <response code="403">Готель поза областю видимості.</response>
    [HttpGet]
    [AllowedRoles(Roles.Administrator, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<PagedResponse<AuditLogResponse>> List([FromQuery] AuditLogListQuery query, CancellationToken cancellationToken)
        => PagedResponse<AuditLogResponse>.From(
            await auditLog.ListAsync(query.ToFilter(), query.ToPageRequest(), cancellationToken),
            AuditLogResponse.From);
}
