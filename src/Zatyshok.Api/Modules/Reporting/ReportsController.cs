using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Infrastructure.Modules.Reporting;

namespace Zatyshok.Api.Modules.Reporting;

/// <summary>
/// Звіти (FR-35, FR-36, UC-24): завантаження номерного фонду і доходи за період, по днях або місяцях, для готелю або
/// всієї мережі. Користувач готелю бачить лише свій готель (FR-02). Доступні номеро-ночі — діючі номери, включно з
/// тими, що на ремонті, помножені на дні періоду; кількість номерів — поточна.
/// </summary>
[ApiController]
[Route("api/v1/reports")]
public class ReportsController(ReportService reports) : ControllerBase
{
    /// <summary>Звіт про завантаження.</summary>
    /// <remarks>
    /// Доступні й зайняті номеро-ночі та відсоток завантаження по днях або місяцях, по кожному готелю і разом.
    /// Зайнята ніч — ніч проживання гостя, якого заселено (зокрема вже виселеного).
    /// </remarks>
    /// <param name="query">Період, готель і розбивка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Звіт.</response>
    /// <response code="400">Період не вказано, він перевернутий або довший за 366 днів.</response>
    /// <response code="403">Готель або вся мережа поза областю видимості користувача.</response>
    /// <response code="404">Готель не знайдено.</response>
    [HttpGet("occupancy")]
    [AllowedRoles(Roles.HotelManager, Roles.Executive, Roles.Accountant, Roles.ReservationAgent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<OccupancyReportResponse> Occupancy([FromQuery] ReportQuery query, CancellationToken cancellationToken)
        => OccupancyReportResponse.Create(await reports.BuildAsync(query.ToRequest(), cancellationToken));

    /// <summary>Звіт про доходи.</summary>
    /// <remarks>
    /// Дохід від проживання і від послуг, ADR і RevPAR по днях або місяцях і порівняння готелів за період. Дохід
    /// береться з позицій рахунків гостей, яких заселено, за датою надання; передоплата скасованого бронювання чи
    /// неявки доходом не є.
    /// </remarks>
    /// <param name="query">Період, готель і розбивка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Звіт.</response>
    /// <response code="400">Період не вказано, він перевернутий або довший за 366 днів.</response>
    /// <response code="403">Готель або вся мережа поза областю видимості користувача.</response>
    /// <response code="404">Готель не знайдено.</response>
    [HttpGet("revenue")]
    [AllowedRoles(Roles.HotelManager, Roles.Executive, Roles.Accountant)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<RevenueReportResponse> Revenue([FromQuery] ReportQuery query, CancellationToken cancellationToken)
        => RevenueReportResponse.Create(await reports.BuildAsync(query.ToRequest(), cancellationToken));
}
