using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Infrastructure.Modules.FrontDesk;

namespace Zatyshok.Api.Modules.FrontDesk;

/// <summary>
/// Робоче місце рецепції (FR-19 – FR-22, UC-12, UC-13, UC-21): панель на сьогодні, закріплення номера, заселення і
/// виселення. Кожна операція змінює бронювання, номер і рахунок в одній транзакції; виселення ще й створює завдання на
/// прибирання. Користувач готелю працює лише з бронюваннями свого готелю (FR-02).
/// </summary>
[ApiController]
[Route("api/v1/front-desk")]
public class FrontDeskController(FrontDeskService frontDesk) : ControllerBase
{
    /// <summary>Панель рецепції.</summary>
    /// <remarks>
    /// На поточну дату готелю: заїзди (підтверджені бронювання, не заселені), виїзди (дата виїзду настала), гості, які
    /// проживають, і кількість номерів за станами. Користувач готелю бачить свій готель без параметра; користувач
    /// мережі вказує готель.
    /// </remarks>
    /// <param name="hotelId" example="22222222-2222-2222-2222-222222222202">Готель; для користувача готелю — лише свій.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Панель.</response>
    /// <response code="400">Готель не вказано.</response>
    /// <response code="403">Вказаний готель поза областю видимості користувача.</response>
    /// <response code="404">Готель не знайдено.</response>
    [HttpGet("dashboard")]
    [AllowedRoles(Roles.Receptionist, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<FrontDeskDashboardResponse> Dashboard([FromQuery] Guid? hotelId, CancellationToken cancellationToken)
        => FrontDeskDashboardResponse.From(await frontDesk.GetDashboardAsync(hotelId, cancellationToken));

    /// <summary>Картка проживання.</summary>
    /// <remarks>Бронювання, гість (з ознакою наявності документа), номер і підсумок рахунку (UC-13, крок 2).</remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Картка.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    [HttpGet("bookings/{id:guid}")]
    [AllowedRoles(Roles.Receptionist, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<StayResponse> Get(Guid id, CancellationToken cancellationToken)
        => StayResponse.From(await frontDesk.GetAsync(id, cancellationToken));

    /// <summary>Номери для заселення.</summary>
    /// <remarks>
    /// Вільні номери готелю, категорія яких вміщує гостей, закріплений за бронюванням номер і номери заброньованої
    /// категорії, що чекають прибирання (UC-12, крок 2). Спершу — закріплений і заброньованої категорії; номер іншої
    /// категорії означає апгрейд за тарифом заброньованої (UC-12 А1).
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Номери.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    [HttpGet("bookings/{id:guid}/rooms")]
    [AllowedRoles(Roles.Receptionist, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IReadOnlyList<RoomOptionResponse>> Rooms(Guid id, CancellationToken cancellationToken)
        => (await frontDesk.GetRoomOptionsAsync(id, cancellationToken)).Select(RoomOptionResponse.From).ToList();

    /// <summary>Закріпити номер.</summary>
    /// <remarks>
    /// У день заїзду за підтвердженим бронюванням закріплюють вільний номер заброньованої категорії (FR-19): номер стає
    /// «заброньованим» і не пропонується іншим гостям. Інший номер можна закріпити, спершу знявши закріплення.
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="request">Номер.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Картка проживання з номером.</response>
    /// <response code="400">Номер не вказано.</response>
    /// <response code="404">Бронювання або номер у готелі бронювання не знайдено.</response>
    /// <response code="409">Бронювання не підтверджене, день заїзду не настав, номер іншої категорії чи не вільний, або вже є закріплений.</response>
    [HttpPost("bookings/{id:guid}/assign-room")]
    [AllowedRoles(Roles.Receptionist)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StayResponse> AssignRoom(Guid id, AssignRoomRequest request, CancellationToken cancellationToken)
        => StayResponse.From(await frontDesk.AssignRoomAsync(id, request.RoomId, cancellationToken));

    /// <summary>Зняти закріплення номера.</summary>
    /// <remarks>Номер знову стає вільним; бронювання лишається підтвердженим.</remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Картка проживання без номера.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    /// <response code="409">За бронюванням немає закріпленого номера, або гостя вже заселено.</response>
    [HttpPost("bookings/{id:guid}/unassign-room")]
    [AllowedRoles(Roles.Receptionist)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StayResponse> UnassignRoom(Guid id, CancellationToken cancellationToken)
        => StayResponse.From(await frontDesk.UnassignRoomAsync(id, cancellationToken));

    /// <summary>Заселити гостя.</summary>
    /// <remarks>
    /// Підтверджене бронювання в день заїзду або пізніше (FR-19, UC-12): бронювання → «гість проживає», номер →
    /// «зайнятий», рахунок відкривається з позицією на кожну ніч або, якщо його відкрила передоплата, звіряється з
    /// ночами — усе в одній транзакції. Номер іншої категорії — апгрейд за тарифом заброньованої з записом в історії
    /// (UC-12 А1). Без типу і номера документа в профілі гостя заселення відхиляється (FR-23, UC-12 А3).
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="request">Номер і коментар.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Картка проживання з відкритим рахунком.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="404">Бронювання або номер у готелі бронювання не знайдено.</response>
    /// <response code="409">Бронювання не підтверджене, день заїзду не настав, номер не вільний або не вміщує гостей, чи в профілі гостя немає документа.</response>
    [HttpPost("bookings/{id:guid}/check-in")]
    [AllowedRoles(Roles.Receptionist)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StayResponse> CheckIn(Guid id, CheckInRequest request, CancellationToken cancellationToken)
        => StayResponse.From(await frontDesk.CheckInAsync(id, request.RoomId, request.Comment, cancellationToken));

    /// <summary>Виселити гостя.</summary>
    /// <remarks>
    /// Бронювання → «завершене», номер → «брудний», рахунок закривається для нових позицій, створюється завдання на
    /// прибирання після виїзду — в одній транзакції (FR-20, UC-13). Достроковий виїзд: дата виїзду стає сьогоднішньою,
    /// рахунок перераховується, переплату повертають платежем-поверненням (UC-13 А1). Неоплачений залишок не дає
    /// виселити, доки менеджер готелю не підтвердить виселення із заборгованістю (UC-13 А2).
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="request">Підтвердження боргу і правило невикористаних ночей; без тіла — обидва ні.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Картка завершеного проживання з закритим рахунком.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    /// <response code="409">Гостя не заселено, або за рахунком є неоплачений залишок.</response>
    [HttpPost("bookings/{id:guid}/check-out")]
    [AllowedRoles(Roles.Receptionist, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StayResponse> CheckOut(
        Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CheckOutRequest? request, CancellationToken cancellationToken)
    {
        request ??= new CheckOutRequest();
        return StayResponse.From(await frontDesk.CheckOutAsync(id, request.ConfirmDebt, request.KeepUnusedNights, cancellationToken));
    }
}
