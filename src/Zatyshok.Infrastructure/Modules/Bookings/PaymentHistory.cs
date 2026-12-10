using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Billing.Events;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Bookings;

/// <summary>
/// A payment or a refund of the booking's invoice goes into the history of the booking (FR-17, table 9.7), in the
/// transaction of the payment: the card of the booking shows the prepayment next to the other changes.
/// </summary>
internal sealed class PaymentHistory(ZatyshokDbContext db) : IDomainEventHandler<PaymentRecorded>
{
    private static readonly Dictionary<string, string> MethodNames = new()
    {
        ["Cash"] = "готівка",
        ["Card"] = "платіжна картка",
        ["BankTransfer"] = "безготівковий переказ",
    };

    public async Task HandleAsync(PaymentRecorded domainEvent, CancellationToken cancellationToken)
    {
        var booking = await db.Bookings.SingleAsync(b => b.Id == domainEvent.BookingId, cancellationToken);
        var kind = domainEvent.IsRefund ? "Повернення коштів" : "Платіж";
        var method = MethodNames.GetValueOrDefault(domainEvent.Method, domainEvent.Method);
        booking.RecordPayment(domainEvent.Amount, $"{kind}, {method}", domainEvent.AuthorUserId, domainEvent.OccurredAtUtc);
    }
}
