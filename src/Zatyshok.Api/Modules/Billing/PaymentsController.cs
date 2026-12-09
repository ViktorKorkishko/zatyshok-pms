using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Infrastructure.Modules.Billing;

namespace Zatyshok.Api.Modules.Billing;

/// <summary>
/// Платежі й повернення (FR-33, UC-18). Внесений платіж не редагується і не видаляється: помилковий анулює бухгалтер.
/// Кожен платіж записується також в історію бронювання (FR-17).
/// </summary>
[ApiController]
[Route("api/v1/payments")]
public class PaymentsController(InvoiceService invoices, TimeProvider time) : ControllerBase
{
    /// <summary>Внести платіж або повернення.</summary>
    /// <remarks>
    /// Платіж за бронюванням: перший платіж нового, підтвердженого або поточного бронювання відкриває рахунок з
    /// позицією на кожну ніч (передоплата, FR-31). Стан рахунку перераховується: «відкритий» → «частково оплачений» →
    /// «оплачений». Платіж, більший за залишок, відхиляється (UC-18 А1); переплату (наприклад, після дострокового
    /// виїзду) повертають платежем типу Refund, не більшим за сплачену суму.
    /// </remarks>
    /// <param name="request">Бронювання, тип, спосіб, сума, час і примітка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Платіж внесено; у відповіді — рахунок, його адреса — у заголовку Location.</response>
    /// <response code="400">Помилки в полях.</response>
    /// <response code="404">Бронювання не знайдено.</response>
    /// <response code="409">Сума перевищує залишок або сплачене, бронювання не приймає передоплату, або рахунок анульовано.</response>
    [HttpPost]
    [AllowedRoles(Roles.Receptionist, Roles.Accountant)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<InvoiceResponse>> Create(NewPaymentRequest request, CancellationToken cancellationToken)
    {
        var invoice = InvoiceResponse.From(await invoices.RecordPaymentAsync(request.ToData(time.GetUtcNow().UtcDateTime), cancellationToken));
        return CreatedAtAction(nameof(InvoicesController.Get), "Invoices", new { id = invoice.Id }, invoice);
    }

    /// <summary>Анулювати платіж.</summary>
    /// <remarks>
    /// Лише бухгалтер, з причиною (UC-18 А2): платіж лишається в рахунку, але не враховується. Платіж, без якого
    /// повернення перевищили б сплачене, анулюють після повернення.
    /// </remarks>
    /// <param name="id" example="dddddddd-dddd-dddd-dddd-dddddddddd01">Ідентифікатор платежу.</param>
    /// <param name="request">Причина.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Рахунок після анулювання платежу.</response>
    /// <response code="400">Причину не вказано.</response>
    /// <response code="404">Платіж не знайдено.</response>
    /// <response code="409">Платіж уже анульовано, рахунок анульовано, або спершу треба анулювати повернення.</response>
    [HttpPost("{id:guid}/void")]
    [AllowedRoles(Roles.Accountant)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<InvoiceResponse> Void(Guid id, VoidRequest request, CancellationToken cancellationToken)
        => InvoiceResponse.From(await invoices.VoidPaymentAsync(id, request.Reason, cancellationToken));
}
