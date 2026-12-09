using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Billing.Contracts;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Billing;

/// <summary>The invoice changes of the front desk (<see cref="IInvoiceLedger"/>, table 9.6).</summary>
internal sealed class InvoiceLedger(ZatyshokDbContext db, KnownHotels knownHotels, TimeProvider time) : IInvoiceLedger
{
    public async Task<IReadOnlyDictionary<Guid, InvoiceSummary>> GetByBookingsAsync(
        IReadOnlyCollection<Guid> bookingIds, CancellationToken cancellationToken)
    {
        var ids = bookingIds.Distinct().ToArray();
        return (await db.Invoices.AsNoTracking()
                .Where(i => ids.Contains(i.BookingId) && i.Status != InvoiceStatus.Voided)
                .ToListAsync(cancellationToken))
            .ToDictionary(i => i.BookingId, Summary);
    }

    public async Task<InvoiceSummary> OpenOrSyncAsync(
        Guid bookingId, Guid hotelId, Guid? corporateClientId, IReadOnlyList<NightPrice> nights, CancellationToken cancellationToken)
    {
        knownHotels.Remember(bookingId, hotelId);
        var invoice = await FindAsync(bookingId, hotelId, cancellationToken);
        if (invoice is null)
        {
            invoice = new Invoice(bookingId, corporateClientId, nights, Now());
            db.Invoices.Add(invoice);
            knownHotels.Remember(invoice.Id, hotelId);
        }
        else
        {
            invoice.SyncAccommodation(nights, Now());
        }

        return Summary(invoice);
    }

    public async Task<InvoiceSummary> SyncNightsAsync(Guid bookingId, Guid hotelId, IReadOnlyList<NightPrice> nights, CancellationToken cancellationToken)
    {
        var invoice = await FindAsync(bookingId, hotelId, cancellationToken) ?? throw NoInvoice();
        invoice.SyncAccommodation(nights, Now());
        return Summary(invoice);
    }

    public async Task<InvoiceSummary> CloseAsync(Guid bookingId, Guid hotelId, CancellationToken cancellationToken)
    {
        var invoice = await FindAsync(bookingId, hotelId, cancellationToken) ?? throw NoInvoice();
        invoice.Close(Now());
        return Summary(invoice);
    }

    private async Task<Invoice?> FindAsync(Guid bookingId, Guid hotelId, CancellationToken cancellationToken)
    {
        knownHotels.Remember(bookingId, hotelId);
        if (await InvoiceLock.FindInvoiceIdAsync(db, bookingId, cancellationToken) is not { } invoiceId)
        {
            return null;
        }

        knownHotels.Remember(invoiceId, hotelId);
        return await InvoiceLock.LockAndLoadAsync(db, invoiceId, cancellationToken);
    }

    // A checked-in stay always has an invoice: it is opened at check-in at the latest (FR-31).
    private static DomainException NoInvoice() => new("У бронювання немає рахунку.");

    private static InvoiceSummary Summary(Invoice invoice)
        => new(invoice.Id, invoice.Status.ToString(), invoice.GetTotal(), invoice.GetPaidAmount(), invoice.GetBalance(), invoice.IsClosed);

    private DateTime Now() => time.GetUtcNow().UtcDateTime;
}
