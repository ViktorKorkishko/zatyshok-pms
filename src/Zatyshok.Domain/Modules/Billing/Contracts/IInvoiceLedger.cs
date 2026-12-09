using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Billing.Contracts;

/// <summary>
/// The invoice of a stay as the front desk sees it (UC-13, step 2). The state is the name of the invoice status
/// (Open, PartiallyPaid, Paid).
/// </summary>
/// <param name="Balance">T − P: what the guest still owes; negative when a refund is due (UC-13 A1).</param>
public sealed record InvoiceSummary(Guid Id, string Status, decimal Total, decimal Paid, decimal Balance, bool IsClosed);

/// <summary>
/// Public contract of the module «Розрахунки» for the front desk (table 9.6): the invoice changes of the check-in and
/// the check-out (FR-19, FR-20, FR-31). Each method that changes an invoice works under the lock of its row
/// (listing 12.2) in the caller's transaction and leaves the saving to the caller, so the booking, the room and the
/// invoice change together.
/// </summary>
public interface IInvoiceLedger
{
    /// <summary>The invoices of the bookings that are not voided, by booking (the stay cards and the dashboard).</summary>
    Task<IReadOnlyDictionary<Guid, InvoiceSummary>> GetByBookingsAsync(IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken);

    /// <summary>
    /// At check-in (FR-31): opens the invoice with a line per night, or makes the lines of the invoice opened by a
    /// prepayment match the nights (UC-12, step 5).
    /// </summary>
    Task<InvoiceSummary> OpenOrSyncAsync(
        Guid bookingId, Guid hotelId, Guid? corporateClientId, IReadOnlyList<NightPrice> nights, CancellationToken cancellationToken);

    /// <summary>The nights of the stay changed (an early departure, UC-13 A1): the accommodation lines follow them.</summary>
    Task<InvoiceSummary> SyncNightsAsync(Guid bookingId, Guid hotelId, IReadOnlyList<NightPrice> nights, CancellationToken cancellationToken);

    /// <summary>At check-out (FR-20): the invoice takes no new lines; its payment state stays (UC-13 A2).</summary>
    Task<InvoiceSummary> CloseAsync(Guid bookingId, Guid hotelId, CancellationToken cancellationToken);
}
