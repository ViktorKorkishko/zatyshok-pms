using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Bookings;

namespace Zatyshok.Api.Modules.Bookings;

/// <summary>
/// Власні бронювання гостя на порталі (FR-11, FR-14, FR-15, FR-17, FR-18; UC-04, UC-06, UC-07, UC-20): створення з
/// автоматичним підтвердженням, зміна, скасування до граничного терміну, список і картка з історією. Гість — той,
/// хто увійшов: бронювання іншого гостя дає 404.
/// </summary>
[ApiController]
[Route("api/v1/me/bookings")]
[AllowedRoles(Roles.Guest)]
public class MyBookingsController(BookingService bookings) : ControllerBase
{
    /// <summary>Мої бронювання.</summary>
    /// <remarks>Від найпізнішої дати заїзду до найранішої; за потреби — лише одного статусу.</remarks>
    /// <param name="query">Статус і сторінка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сторінка списку.</response>
    /// <response code="400">Некоректні параметри сторінки.</response>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<PagedResponse<BookingSummaryResponse>> List([FromQuery] MyBookingListQuery query, CancellationToken cancellationToken)
        => PagedResponse<BookingSummaryResponse>.From(
            await bookings.ListOwnAsync(query.Status, query.ToPageRequest(), cancellationToken),
            BookingSummaryResponse.From);

    /// <summary>Моє бронювання.</summary>
    /// <remarks>Картка з ночами та історією змін (FR-17).</remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Картка бронювання.</response>
    /// <response code="404">Бронювання не знайдено серед власних.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<BookingResponse> Get(Guid id, CancellationToken cancellationToken)
        => BookingResponse.From(await bookings.GetOwnAsync(id, cancellationToken));

    /// <summary>Забронювати номер.</summary>
    /// <remarks>
    /// Система в одній транзакції повторно перевіряє доступність, створює бронювання і одразу його підтверджує; в
    /// історії два записи, а в черзі — лист-підтвердження з умовами скасування (UC-04, кроки 6–7). Якщо номер щойно
    /// забронював інший гість, відповідь 409 (UC-04 А3). Джерело бронювання — Portal.
    /// </remarks>
    /// <param name="request">Готель, категорія, дати, гості і побажання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Бронювання підтверджено; адреса картки — у заголовку Location.</response>
    /// <response code="400">Помилки в полях: дати, кількість гостей понад місткість категорії.</response>
    /// <response code="404">Готель або категорію не знайдено.</response>
    /// <response code="409">Немає вільних номерів, готель чи категорію деактивовано або немає тарифу.</response>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BookingResponse>> Create(GuestBookingRequest request, CancellationToken cancellationToken)
    {
        var booking = await bookings.CreateOwnAsync(request.ToData(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = booking.Booking.Id }, BookingResponse.From(booking));
    }

    /// <summary>Змінити моє бронювання.</summary>
    /// <remarks>
    /// Ті самі правила, що й для оператора (FR-14, UC-06): нові дати чи категорія перевіряються на доступність, вартість
    /// перераховується, нова дата заїзду переносить граничний термін скасування, а лист про зміну ставиться в чергу.
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="request">Нові значення полів.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Бронювання після зміни.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="404">Бронювання не знайдено серед власних або категорію не знайдено.</response>
    /// <response code="409">Немає вільних номерів або бронювання в іншому статусі.</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<BookingResponse> Change(Guid id, BookingChangeRequest request, CancellationToken cancellationToken)
        => BookingResponse.From(await bookings.ChangeOwnAsync(id, request.ToData(), cancellationToken));

    /// <summary>Скасувати моє бронювання.</summary>
    /// <remarks>
    /// Без причини, але лише до граничного терміну безкоштовного скасування (`freeCancellationUntilUtc`, FR-15).
    /// Пізніше відповідь 409 з контактами готелю: скасувати може лише готель (UC-07 А1).
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Бронювання скасовано.</response>
    /// <response code="404">Бронювання не знайдено серед власних.</response>
    /// <response code="409">Граничний термін минув або бронювання в іншому статусі.</response>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<BookingResponse> Cancel(Guid id, CancellationToken cancellationToken)
        => BookingResponse.From(await bookings.CancelOwnAsync(id, cancellationToken));
}
