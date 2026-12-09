using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Billing;

/// <summary>
/// The lock of the invoice row (listing 12.2), required before every change of a line or a payment: a payment that
/// keeps the invoice status inserts only a Payments row, so the xmin token of the invoice is not checked and two
/// payments at once could overpay it (InvoiceConfiguration). The lock is a statement of its own, and the invoice with
/// its lines and payments is loaded after it, so it is seen as the transaction before ours left it.
/// </summary>
internal static class InvoiceLock
{
    /// <summary>The id of the invoice of the booking that is not voided (FR-31: at most one), or null.</summary>
    public static async Task<Guid?> FindInvoiceIdAsync(ZatyshokDbContext db, Guid bookingId, CancellationToken cancellationToken)
        => await db.Invoices.AsNoTracking()
            .Where(i => i.BookingId == bookingId && i.Status != InvoiceStatus.Voided)
            .Select(i => (Guid?)i.Id)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Locks the invoice row in the current transaction and loads the invoice tracked.</summary>
    public static async Task<Invoice> LockAndLoadAsync(ZatyshokDbContext db, Guid invoiceId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM billing."Invoices" WHERE "Id" = {invoiceId} FOR UPDATE""", cancellationToken);
        return await db.Invoices.SingleOrDefaultAsync(i => i.Id == invoiceId, cancellationToken)
               ?? throw new NotFoundException("Рахунок не знайдено.");
    }
}
