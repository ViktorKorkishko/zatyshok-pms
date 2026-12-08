using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Billing;

namespace Zatyshok.Api.Modules.Billing;

/// <summary>
/// Рахунки проживання (FR-31, FR-32, UC-18): перегляд з позиціями і платежами, додаткові послуги, анулювання.
/// Рахунок відкриває перший платіж (`POST /api/v1/payments`) або заселення. Користувач готелю бачить лише рахунки
/// бронювань свого готелю (FR-02).
/// </summary>
[ApiController]
[Route("api/v1/invoices")]
public class InvoicesController(InvoiceService invoices) : ControllerBase
{
    /// <summary>Список рахунків.</summary>
    /// <remarks>Від нових до старих. Фільтр за бронюванням знаходить його рахунок, зокрема анульований.</remarks>
    /// <param name="query">Фільтри і сторінка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сторінка списку.</response>
    /// <response code="400">Некоректні фільтри або параметри сторінки.</response>
    /// <response code="403">Вказаний готель поза областю видимості користувача.</response>
    [HttpGet]
    [AllowedRoles(Roles.Receptionist, Roles.HotelManager, Roles.Accountant)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<PagedResponse<InvoiceResponse>> List([FromQuery] InvoiceListQuery query, CancellationToken cancellationToken)
    {
        var page = await invoices.ListAsync(query.ToFilter(), query.ToPageRequest(), cancellationToken);
        return PagedResponse<InvoiceResponse>.From(page, InvoiceResponse.From);
    }

    /// <summary>Рахунок.</summary>
    /// <remarks>Позиції проживання по ночах, послуги, платежі, сума, сплачено і залишок (UC-13, крок 2).</remarks>
    /// <param name="id" example="cccccccc-cccc-cccc-cccc-cccccccccc01">Ідентифікатор рахунку.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Рахунок.</response>
    /// <response code="404">Рахунок не знайдено.</response>
    [HttpGet("{id:guid}")]
    [AllowedRoles(Roles.Receptionist, Roles.HotelManager, Roles.Accountant)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<InvoiceResponse> Get(Guid id, CancellationToken cancellationToken)
        => InvoiceResponse.From(await invoices.GetAsync(id, cancellationToken));

    /// <summary>Додати послугу.</summary>
    /// <remarks>
    /// Позиція з довідника послуг із кількістю (FR-32); ціну можна змінити, зміну фіксує журнал аудиту. Оплачений
    /// рахунок повертається в «частково оплачений». Закритий під час виселення рахунок нових позицій не приймає.
    /// </remarks>
    /// <param name="id" example="cccccccc-cccc-cccc-cccc-cccccccccc01">Ідентифікатор рахунку.</param>
    /// <param name="request">Послуга, кількість, ціна і дата.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Позицію додано; у відповіді — рахунок, його адреса — у заголовку Location.</response>
    /// <response code="400">Помилки в полях або послугу не знайдено.</response>
    /// <response code="404">Рахунок не знайдено.</response>
    /// <response code="409">Рахунок закрито або анульовано, чи послугу деактивовано.</response>
    [HttpPost("{id:guid}/items")]
    [AllowedRoles(Roles.Receptionist)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<InvoiceResponse>> AddService(Guid id, NewServiceLineRequest request, CancellationToken cancellationToken)
    {
        var invoice = InvoiceResponse.From(await invoices.AddServiceAsync(id, request.ToData(), cancellationToken));
        return CreatedAtAction(nameof(Get), new { id = invoice.Id }, invoice);
    }

    /// <summary>Видалити помилкову послугу.</summary>
    /// <remarks>
    /// Лише позицію послуги: ночі проживання змінюються разом із датами бронювання. Видалення фіксує журнал аудиту;
    /// якщо рахунок став переплаченим, різницю повертають платежем-поверненням (UC-18).
    /// </remarks>
    /// <param name="id">Ідентифікатор рахунку.</param>
    /// <param name="itemId">Ідентифікатор позиції.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="204">Позицію видалено.</response>
    /// <response code="404">Рахунок не знайдено.</response>
    /// <response code="409">Позиції немає в рахунку, це ніч проживання, або рахунок анульовано.</response>
    // No example ids, unlike the other actions: "Try it out" in Swagger would delete a seeded record.
    [HttpDelete("{id:guid}/items/{itemId:guid}")]
    [AllowedRoles(Roles.Receptionist)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveItem(Guid id, Guid itemId, CancellationToken cancellationToken)
    {
        await invoices.RemoveItemAsync(id, itemId, cancellationToken);
        return NoContent();
    }

    /// <summary>Анулювати рахунок.</summary>
    /// <remarks>
    /// Лише бухгалтер, з причиною (UC-18 А2). Анульований рахунок не змінюється; бронювання може отримати новий
    /// рахунок наступним платежем або під час заселення.
    /// </remarks>
    /// <param name="id" example="cccccccc-cccc-cccc-cccc-cccccccccc01">Ідентифікатор рахунку.</param>
    /// <param name="request">Причина.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Рахунок після анулювання.</response>
    /// <response code="400">Причину не вказано.</response>
    /// <response code="404">Рахунок не знайдено.</response>
    /// <response code="409">Рахунок уже анульовано.</response>
    [HttpPost("{id:guid}/void")]
    [AllowedRoles(Roles.Accountant)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<InvoiceResponse> Void(Guid id, VoidRequest request, CancellationToken cancellationToken)
        => InvoiceResponse.From(await invoices.VoidAsync(id, request.Reason, cancellationToken));
}
