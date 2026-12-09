using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Housekeeping;

namespace Zatyshok.Api.Modules.Housekeeping;

/// <summary>
/// Несправності номерів (FR-30, UC-16): реєстрація виводить номер з експлуатації, усунення повертає його і створює
/// завдання на генеральне прибирання. Користувач готелю бачить лише несправності свого готелю (FR-02).
/// </summary>
[ApiController]
[Route("api/v1/maintenance-issues")]
public class MaintenanceIssuesController(MaintenanceIssueService issues) : ControllerBase
{
    /// <summary>Список несправностей.</summary>
    /// <remarks>
    /// Не усунені — першими, далі за часом виявлення від нових до старих. З фільтром `isOpen=true` це перелік, який
    /// старша покоївка передає інженерно-технічній службі (UC-16, крок 4).
    /// </remarks>
    /// <param name="query">Фільтри і сторінка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сторінка списку.</response>
    /// <response code="400">Некоректні фільтри або параметри сторінки.</response>
    /// <response code="403">Вказаний готель поза областю видимості користувача.</response>
    [HttpGet]
    [AllowedRoles(Roles.Housekeeper, Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<PagedResponse<MaintenanceIssueResponse>> List([FromQuery] MaintenanceIssueListQuery query, CancellationToken cancellationToken)
    {
        var page = await issues.ListAsync(query.ToFilter(), query.ToPageRequest(), cancellationToken);
        return PagedResponse<MaintenanceIssueResponse>.From(page, MaintenanceIssueResponse.From);
    }

    /// <summary>Картка несправності.</summary>
    /// <param name="id" example="eeeeeeee-eeee-eeee-eeee-eeeeeeeeee01">Ідентифікатор несправності.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Несправність.</response>
    /// <response code="404">Несправність не знайдено.</response>
    [HttpGet("{id:guid}")]
    [AllowedRoles(Roles.Housekeeper, Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<MaintenanceIssueResponse> Get(Guid id, CancellationToken cancellationToken)
        => MaintenanceIssueResponse.From(await issues.GetAsync(id, cancellationToken));

    /// <summary>Зареєструвати несправність.</summary>
    /// <remarks>
    /// Вільний номер або номер, що потребує прибирання, переходить у стан «на ремонті» і зникає з доступності, доки
    /// несправність не усунуть (FR-30). Система робить це в одній транзакції під блокуванням тарифу пари
    /// «готель – категорія», тож номер не продадуть у ту саму мить. Покоївка, яка виявила несправність під час
    /// прибирання, вказує своє завдання (UC-14 А1).
    ///
    /// Зайнятий номер з експлуатації не виводять: опис несправності дописують у його примітки
    /// (`POST /api/v1/rooms/{id}/notes`, UC-16 А1). З заброньованого номера спершу знімають призначення на рецепції.
    ///
    /// Якщо через виведення номера на якісь із найближчих 30 ночей підтверджених бронювань його категорії стало більше,
    /// ніж номерів, відповідь перелічує ці ночі в `shortage`, а кожен менеджер готелю отримує лист-попередження
    /// (UC-16 А2). Несправність реєструється в будь-якому разі: номер справді не можна продати.
    /// </remarks>
    /// <param name="request">Номер і опис.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Несправність зареєстровано; адреса картки — у заголовку Location.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="404">Номер не знайдено.</response>
    /// <response code="409">Номер зайнятий, заброньований, уже на ремонті або деактивований.</response>
    [HttpPost]
    [AllowedRoles(Roles.Housekeeper, Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MaintenanceIssueResponse>> Create(NewMaintenanceIssueRequest request, CancellationToken cancellationToken)
    {
        var issue = MaintenanceIssueResponse.From(await issues.RegisterAsync(request.ToReport(), cancellationToken));
        return CreatedAtAction(nameof(Get), new { id = issue.Id }, issue);
    }

    /// <summary>Усунути несправність і повернути номер в експлуатацію.</summary>
    /// <remarks>
    /// Несправність закривається, номер переходить зі стану «на ремонті» у стан «потребує прибирання», і система
    /// створює завдання на генеральне прибирання (FR-27). Після прибирання номер стане вільним (FR-29).
    /// </remarks>
    /// <param name="id" example="eeeeeeee-eeee-eeee-eeee-eeeeeeeeee01">Ідентифікатор несправності.</param>
    /// <param name="request">Що зроблено.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Несправність після усунення.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="404">Несправність не знайдено.</response>
    /// <response code="409">Несправність уже усунено.</response>
    [HttpPost("{id:guid}/resolve")]
    [AllowedRoles(Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<MaintenanceIssueResponse> Resolve(Guid id, ResolveMaintenanceIssueRequest request, CancellationToken cancellationToken)
        => MaintenanceIssueResponse.From(await issues.ResolveAsync(id, request.ResolutionNote, cancellationToken));
}
