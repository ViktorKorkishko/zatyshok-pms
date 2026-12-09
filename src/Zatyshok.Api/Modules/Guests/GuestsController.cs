using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Errors;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Guests;

namespace Zatyshok.Api.Modules.Guests;

/// <summary>
/// Профілі гостів (FR-23) і пошук гостя (FR-24): перед створенням бронювання оператор шукає гостя і, якщо
/// профілю немає, створює новий (UC-05, крок 2). Профіль належить мережі, а не готелю.
/// </summary>
/// <remarks>
/// NFR-09 limits the document data (type, number and the search by it) to the receptionist and the hotel
/// manager: the reservation agent gets the profile without them, may not search by them or set them, and a
/// change by the agent keeps the document of the profile. The guest edits the own profile on the portal
/// through other endpoints.
/// </remarks>
[ApiController]
[Route("api/v1/guests")]
public class GuestsController(GuestService guests) : ControllerBase
{
    /// <summary>Знайти гостя.</summary>
    /// <remarks>
    /// Пошук за початком прізвища, телефоном (у будь-якому записі), електронною поштою або номером документа;
    /// кілька умов поєднуються через «і». Знеособлені профілі не знаходяться. Профілі впорядковано за прізвищем,
    /// ім'ям і по батькові.
    ///
    /// Номер документа в пошуку й відповіді бачать лише оператор рецепції і менеджер готелю (NFR-09); для
    /// оператора відділу бронювання поля документа порожні, а пошук за документом дає 403.
    /// </remarks>
    /// <param name="query">Умови пошуку і сторінка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сторінка знайдених профілів.</response>
    /// <response code="400">Некоректні умови або параметри сторінки.</response>
    /// <response code="403">Пошук за документом без права бачити документи (NFR-09).</response>
    [HttpGet]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResponse<GuestResponse>>> List([FromQuery] GuestListQuery query, CancellationToken cancellationToken)
    {
        if (!SeesDocuments && !string.IsNullOrWhiteSpace(query.DocumentNumber))
        {
            return DocumentsForbidden();
        }

        var page = await guests.ListAsync(query.ToFilter(), query.ToPageRequest(), cancellationToken);
        return PagedResponse<GuestResponse>.From(page, guest => GuestResponse.From(guest, SeesDocuments));
    }

    /// <summary>Профіль гостя.</summary>
    /// <param name="id" example="99999999-9999-9999-9999-999999999902">Ідентифікатор профілю.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Профіль.</response>
    /// <response code="404">Профіль не знайдено.</response>
    [HttpGet("{id:guid}")]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<GuestResponse> Get(Guid id, CancellationToken cancellationToken)
        => GuestResponse.From(await guests.GetAsync(id, cancellationToken), SeesDocuments);

    /// <summary>Створити профіль гостя.</summary>
    /// <remarks>
    /// Профіль без облікового запису порталу (UC-05, крок 2): достатньо прізвища, імені і телефону або
    /// електронної пошти. Документні дані потрібні лише під час заселення (FR-23).
    ///
    /// Профіль з таким самим телефоном чи поштою не відхиляється (телефон може бути спільним у родині), тому
    /// спершу знайдіть гостя через `GET /api/v1/guests` і за наявності оберіть знайдений профіль (UC-09 А1).
    /// </remarks>
    /// <param name="request">Поля профілю.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Профіль створено; адреса — у заголовку Location.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="403">Документні дані без права їх вносити (NFR-09).</response>
    [HttpPost]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<GuestResponse>> Create(GuestRequest request, CancellationToken cancellationToken)
    {
        if (!SeesDocuments && request.HasDocument)
        {
            return DocumentsForbidden();
        }

        var guest = await guests.CreateAsync(request.ToData(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = guest.Id }, GuestResponse.From(guest, SeesDocuments));
    }

    /// <summary>Змінити профіль гостя.</summary>
    /// <remarks>
    /// Замінює всі поля профілю: невказане необов'язкове поле стає порожнім. Знеособлений профіль не змінюється (UC-09).
    /// Оператор відділу бронювання документ не вказує: документ профілю залишається без змін (NFR-09).
    /// </remarks>
    /// <param name="id" example="99999999-9999-9999-9999-999999999902">Ідентифікатор профілю.</param>
    /// <param name="request">Нові значення полів.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Профіль після зміни.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="403">Документні дані без права їх вносити (NFR-09).</response>
    /// <response code="404">Профіль не знайдено.</response>
    /// <response code="409">Профіль знеособлено.</response>
    [HttpPut("{id:guid}")]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GuestResponse>> Update(Guid id, GuestRequest request, CancellationToken cancellationToken)
    {
        if (!SeesDocuments && request.HasDocument)
        {
            return DocumentsForbidden();
        }

        var guest = await guests.UpdateAsync(id, request.ToData(), cancellationToken, keepDocument: !SeesDocuments);
        return GuestResponse.From(guest, SeesDocuments);
    }

    // NFR-09: document data only for the receptionist and the hotel manager.
    private bool SeesDocuments => User.IsInRole(Roles.Receptionist) || User.IsInRole(Roles.HotelManager);

    private ObjectResult DocumentsForbidden() => ProblemDetailsSetup.Result(
        HttpContext,
        StatusCodes.Status403Forbidden,
        "Документні дані гостя доступні лише оператору рецепції і менеджеру готелю (NFR-09).");
}
