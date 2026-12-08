using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Billing.Events;

/// <summary>
/// A payment or a refund was recorded in the invoice of a booking (FR-33, table 9.7): «Бронювання» writes it into
/// the history of the booking (FR-17) in the same transaction. The method is the name of <see cref="PaymentMethod"/>.
/// </summary>
/// <param name="Amount">Always positive, also for a refund.</param>
public sealed record PaymentRecorded(
    Guid BookingId, Guid InvoiceId, Guid PaymentId, bool IsRefund, string Method, decimal Amount, Guid AuthorUserId, DateTime OccurredAtUtc)
    : IDomainEvent;
