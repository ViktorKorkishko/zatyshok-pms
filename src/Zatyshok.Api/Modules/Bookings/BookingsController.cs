using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Bookings;

namespace Zatyshok.Api.Modules.Bookings;

/// <summary>
/// Бронювання робочого місця персоналу (FR-12 – FR-18, UC-05 – UC-07): створення оператором, підтвердження, зміна,
/// скасування, список і картка з історією. Оператор рецепції бачить і змінює лише бронювання свого готелю (FR-02):
/// бронювання іншого готелю — 404, явно вказаний інший готель — 403.
/// </summary>
/// <remarks>
/// The guest's own bookings on the portal (FR-11, FR-14, FR-15 for the guest) get endpoints of their own with
/// sign-in: the guest is the signed-in user, not a value of the request. Until sign-in the history records have no
/// author (null, shown as the system).
/// </remarks>
[ApiController]
[Route("api/v1/bookings")]
public class BookingsController(BookingService bookings) : ControllerBase
{
    /// <summary>Список бронювань.</summary>
    /// <remarks>
    /// Фільтри за готелем, статусом, датами заїзду й виїзду, прізвищем гостя (початок прізвища), джерелом і номером
    /// бронювання. Бронювання впорядковано за датою заїзду і номером.
    /// </remarks>
    /// <param name="query">Фільтри і сторінка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сторінка списку.</response>
    /// <response code="400">Некоректні фільтри або параметри сторінки.</response>
    /// <response code="403">Вказаний готель поза областю видимості користувача.</response>
    [HttpGet]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<PagedResponse<BookingSummaryResponse>> List([FromQuery] BookingListQuery query, CancellationToken cancellationToken)
    {
        var page = await bookings.ListAsync(query.ToFilter(), query.ToPageRequest(), cancellationToken);
        return PagedResponse<BookingSummaryResponse>.From(page, BookingSummaryResponse.From);
    }

    /// <summary>Картка бронювання.</summary>
    /// <remarks>Усі дані бронювання, ночі з цінами та історія змін з автором, часом і значеннями до й після (FR-17).</remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Бронювання.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    [HttpGet("{id:guid}")]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent, Roles.HotelManager)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<BookingResponse> Get(Guid id, CancellationToken cancellationToken)
        => BookingResponse.From(await bookings.GetAsync(id, cancellationToken));

    /// <summary>Створити бронювання.</summary>
    /// <remarks>
    /// Бронювання для наявного профілю гостя (UC-05): спершу знайдіть гостя (`GET /api/v1/guests`) або створіть
    /// профіль. Система в одній транзакції блокує тариф пари «готель – категорія», перевіряє доступність на кожну
    /// ніч і створює бронювання, тож з двох одночасних запитів на останній номер один отримує 201, а другий — 409.
    ///
    /// Якщо позначено «підтверджено гостем» (`confirmedByGuest`), бронювання одразу підтверджене і гостю з
    /// електронною поштою ставиться в чергу лист (FR-39); інакше воно нове, номерів не утримує і чекає на
    /// підтвердження (`POST …/confirm`). Вартість — сума цін ночей за поточним тарифом (FR-08); граничний термін
    /// безкоштовного скасування — за правилами готелю (FR-15).
    /// </remarks>
    /// <param name="request">Поля бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Бронювання створено; адреса картки — у заголовку Location.</response>
    /// <response code="400">
    /// Помилки в полях: виїзд не пізніше заїзду, заїзд раніше поточної дати готелю, гостей більше, ніж уміщує категорія.
    /// </response>
    /// <response code="403">Готель поза областю видимості користувача.</response>
    /// <response code="404">Готель, категорію, профіль гостя або корпоративного клієнта не знайдено.</response>
    /// <response code="409">Немає вільних номерів на одну з ночей, готель чи категорію деактивовано або немає тарифу.</response>
    [HttpPost]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BookingResponse>> Create(NewBookingRequest request, CancellationToken cancellationToken)
    {
        var booking = await bookings.CreateAsync(request.ToData(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = booking.Booking.Id }, BookingResponse.From(booking));
    }

    /// <summary>Змінити бронювання.</summary>
    /// <remarks>
    /// Змінює дати, категорію, кількість гостей і побажання нового або підтвердженого бронювання (FR-14, UC-06).
    /// Нові дати чи категорію система перевіряє під блокуванням тарифу, враховуючи, що бронювання звільняє свої
    /// старі дати. Ночі, що залишаються, зберігають свою ціну; нові ночі й нова категорія — за поточним тарифом.
    /// Нова дата заїзду переносить граничний термін безкоштовного скасування. Кожне змінене поле записується в
    /// історію, а гостю підтвердженого бронювання ставиться в чергу лист про зміну.
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="request">Нові значення полів.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Бронювання після зміни.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="404">Бронювання або категорію не знайдено.</response>
    /// <response code="409">
    /// Немає вільних номерів, бронювання в іншому статусі, номер уже призначено або бронювання щойно змінив інший користувач.
    /// </response>
    [HttpPut("{id:guid}")]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<BookingResponse> Change(Guid id, BookingChangeRequest request, CancellationToken cancellationToken)
        => BookingResponse.From(await bookings.ChangeAsync(id, request.ToData(), cancellationToken));

    /// <summary>Підтвердити бронювання.</summary>
    /// <remarks>
    /// Нове бронювання стає підтвердженим, наприклад після передоплати (FR-13, UC-06 А2). Нове бронювання номерів
    /// не утримує, тому система ще раз перевіряє доступність під блокуванням тарифу; якщо номерів уже немає,
    /// підтвердження відхиляється. Гостю з електронною поштою ставиться в чергу лист-підтвердження (FR-39).
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb02">Ідентифікатор бронювання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Бронювання після підтвердження.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    /// <response code="409">Бронювання не нове або немає вільних номерів.</response>
    [HttpPost("{id:guid}/confirm")]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<BookingResponse> Confirm(Guid id, CancellationToken cancellationToken)
        => BookingResponse.From(await bookings.ConfirmAsync(id, cancellationToken));

    /// <summary>Скасувати бронювання.</summary>
    /// <remarks>
    /// Оператор скасовує нове або підтверджене бронювання в будь-який момент до заселення із зазначенням причини
    /// (FR-15, UC-07). Підтверджене бронювання звільняє доступність, попередньо призначений номер стає вільним, гостю
    /// підтвердженого бронювання ставиться в чергу лист про скасування.
    /// </remarks>
    /// <param name="id" example="bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01">Ідентифікатор бронювання.</param>
    /// <param name="request">Причина скасування.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Бронювання після скасування.</response>
    /// <response code="400">Не вказано причину.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    /// <response code="409">Бронювання вже заселене, завершене, скасоване або неявка.</response>
    [HttpPost("{id:guid}/cancel")]
    [AllowedRoles(Roles.Receptionist, Roles.ReservationAgent)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<BookingResponse> Cancel(Guid id, CancelBookingRequest request, CancellationToken cancellationToken)
        => BookingResponse.From(await bookings.CancelAsync(id, request.Reason, cancellationToken));
}
