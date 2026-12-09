using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Housekeeping;

namespace Zatyshok.Api.Modules.Housekeeping;

/// <summary>
/// Завдання на прибирання (FR-27 – FR-29, UC-14, UC-15, UC-23). Система створює завдання після виїзду гостя і після
/// усунення несправності; старша покоївка планує поточні й генеральні прибирання, призначає їх покоївкам свого готелю
/// і скасовує непотрібні. Покоївка бачить лише свої завдання, починає і завершує їх; завершене прибирання робить
/// номер вільним (FR-29).
/// </summary>
[ApiController]
[Route("api/v1/housekeeping-tasks")]
public class HousekeepingTasksController(HousekeepingTaskService tasks) : ControllerBase
{
    /// <summary>Список завдань на прибирання.</summary>
    /// <remarks>
    /// Покоївка бачить лише призначені їй завдання (UC-23), старша покоївка і менеджер — усі завдання свого готелю.
    /// Відкриті завдання йдуть першими: за пріоритетом, терміном і часом створення; виконані й скасовані — в кінці.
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
    public async Task<PagedResponse<HousekeepingTaskResponse>> List([FromQuery] HousekeepingTaskListQuery query, CancellationToken cancellationToken)
    {
        var page = await tasks.ListAsync(query.ToFilter(), query.ToPageRequest(), cancellationToken);
        return PagedResponse<HousekeepingTaskResponse>.From(page, HousekeepingTaskResponse.From);
    }

    /// <summary>Покоївки готелю.</summary>
    /// <remarks>Покоївки з діючим обліковим записом, яким можна призначити завдання (UC-15, крок 2).</remarks>
    /// <param name="hotelId" example="22222222-2222-2222-2222-222222222201">Готель; користувач готелю може не вказувати свій.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Покоївки за ПІБ.</response>
    /// <response code="400">Готель не вказано.</response>
    /// <response code="403">Готель поза областю видимості користувача.</response>
    [HttpGet("housekeepers")]
    [AllowedRoles(Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<HousekeeperResponse>> Housekeepers([FromQuery] Guid? hotelId, CancellationToken cancellationToken)
        => (await tasks.GetHousekeepersAsync(hotelId, cancellationToken)).Select(HousekeeperResponse.From).ToList();

    /// <summary>Картка завдання.</summary>
    /// <param name="id" example="ffffffff-ffff-ffff-ffff-ffffffffff01">Ідентифікатор завдання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Завдання.</response>
    /// <response code="404">Завдання не знайдено.</response>
    [HttpGet("{id:guid}")]
    [AllowedRoles(Roles.Housekeeper, Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<HousekeepingTaskResponse> Get(Guid id, CancellationToken cancellationToken)
        => HousekeepingTaskResponse.From(await tasks.GetAsync(id, cancellationToken));

    /// <summary>Створити завдання.</summary>
    /// <remarks>
    /// Позапланове поточне (Routine) або генеральне (Deep) прибирання (UC-15). Завдання після виїзду гостя створює
    /// система під час виїзду (FR-27). Нове завдання ще нікому не призначене.
    /// </remarks>
    /// <param name="request">Номер, тип, пріоритет і термін.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Завдання створено; адреса картки — у заголовку Location.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="404">Номер не знайдено.</response>
    /// <response code="409">Номер деактивовано.</response>
    [HttpPost]
    [AllowedRoles(Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<HousekeepingTaskResponse>> Create(NewHousekeepingTaskRequest request, CancellationToken cancellationToken)
    {
        var task = HousekeepingTaskResponse.From(await tasks.CreateAsync(request.ToData(), cancellationToken));
        return CreatedAtAction(nameof(Get), new { id = task.Id }, task);
    }

    /// <summary>Призначити або перепризначити завдання.</summary>
    /// <remarks>
    /// Завдання отримує покоївка готелю цього номера (UC-15, кроки 2–3). Перепризначити завдання іншій покоївці можна
    /// і тоді, коли прибирання вже почалося (UC-15 А1); перепризначення записується в журнал аудиту.
    /// </remarks>
    /// <param name="id" example="ffffffff-ffff-ffff-ffff-ffffffffff01">Ідентифікатор завдання.</param>
    /// <param name="request">Покоївка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Завдання після призначення.</response>
    /// <response code="400">Це не покоївка готелю цього номера або її обліковий запис заблоковано.</response>
    /// <response code="404">Завдання не знайдено.</response>
    /// <response code="409">Завдання вже виконане або скасоване.</response>
    [HttpPost("{id:guid}/assign")]
    [AllowedRoles(Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<HousekeepingTaskResponse> Assign(Guid id, AssignTaskRequest request, CancellationToken cancellationToken)
        => HousekeepingTaskResponse.From(await tasks.AssignAsync(id, request.AssignedToUserId, cancellationToken));

    /// <summary>Почати прибирання.</summary>
    /// <remarks>Покоївка, якій призначено завдання, позначає початок роботи (UC-14, крок 1).</remarks>
    /// <param name="id" example="ffffffff-ffff-ffff-ffff-ffffffffff01">Ідентифікатор завдання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Завдання в роботі.</response>
    /// <response code="404">Завдання не знайдено.</response>
    /// <response code="409">Завдання не призначене, призначене іншій покоївці або вже розпочате.</response>
    [HttpPost("{id:guid}/start")]
    [AllowedRoles(Roles.Housekeeper)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<HousekeepingTaskResponse> Start(Guid id, CancellationToken cancellationToken)
        => HousekeepingTaskResponse.From(await tasks.StartAsync(id, cancellationToken));

    /// <summary>Завершити прибирання.</summary>
    /// <remarks>
    /// Покоївка позначає завдання виконаним (UC-14, кроки 2–3). Номер, що потребував прибирання, у тій самій
    /// транзакції стає вільним і повертається в продаж (FR-29). Номер на ремонті таким і лишається, доки несправність
    /// не усунуть (UC-14 А1).
    /// </remarks>
    /// <param name="id" example="ffffffff-ffff-ffff-ffff-ffffffffff01">Ідентифікатор завдання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Завдання виконано.</response>
    /// <response code="404">Завдання не знайдено.</response>
    /// <response code="409">Прибирання не розпочато або завдання призначене іншій покоївці.</response>
    [HttpPost("{id:guid}/complete")]
    [AllowedRoles(Roles.Housekeeper)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<HousekeepingTaskResponse> Complete(Guid id, CancellationToken cancellationToken)
        => HousekeepingTaskResponse.From(await tasks.CompleteAsync(id, cancellationToken));

    /// <summary>Прибрати номер першочергово.</summary>
    /// <remarks>
    /// Рецепція чекає на номер, який ще не прибрано (UC-12 А1): відкриті завдання на прибирання номера отримують
    /// високий пріоритет, і покоївка бачить їх першими (UC-23). Стан завдань не змінюється.
    /// </remarks>
    /// <param name="request">Номер.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Відкриті завдання номера з високим пріоритетом.</response>
    /// <response code="400">Номер не вказано.</response>
    /// <response code="404">Номер не знайдено або він поза областю видимості користувача.</response>
    /// <response code="409">Для номера немає відкритого завдання на прибирання.</response>
    [HttpPost("urgent")]
    [AllowedRoles(Roles.Receptionist, Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IReadOnlyList<HousekeepingTaskResponse>> MakeUrgent(UrgentCleaningRequest request, CancellationToken cancellationToken)
        => (await tasks.MakeRoomUrgentAsync(request.RoomId, cancellationToken)).Select(HousekeepingTaskResponse.From).ToList();

    /// <summary>Скасувати завдання.</summary>
    /// <remarks>Непотрібне завдання скасовують, наприклад коли гість продовжив проживання (UC-14 А2).</remarks>
    /// <param name="id" example="ffffffff-ffff-ffff-ffff-ffffffffff01">Ідентифікатор завдання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Завдання скасовано.</response>
    /// <response code="404">Завдання не знайдено.</response>
    /// <response code="409">Завдання вже виконане або скасоване.</response>
    [HttpPost("{id:guid}/cancel")]
    [AllowedRoles(Roles.HeadHousekeeper, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<HousekeepingTaskResponse> Cancel(Guid id, CancellationToken cancellationToken)
        => HousekeepingTaskResponse.From(await tasks.CancelAsync(id, cancellationToken));
}
