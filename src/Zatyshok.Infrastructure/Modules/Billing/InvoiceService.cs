using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Bookings.Contracts;
using Zatyshok.Domain.Modules.Guests.Contracts;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Billing;

/// <summary>A payment or a refund of the invoice of a booking (FR-33, UC-18).</summary>
/// <param name="PaidAtUtc">When the money was paid, as the operator gives it.</param>
public record PaymentData(Guid BookingId, PaymentKind Kind, PaymentMethod Method, decimal Amount, DateTime PaidAtUtc, string? Note);

/// <summary>A service line (FR-32): the catalog price unless <paramref name="UnitPrice"/> overrides it.</summary>
/// <param name="ServiceDate">The day of the service; null — today of the hotel.</param>
public record ServiceLineData(Guid ServiceId, int Quantity, decimal? UnitPrice, DateOnly? ServiceDate);

/// <summary>Filters of the invoice list; null means "any".</summary>
public record InvoiceFilter(Guid? HotelId, Guid? BookingId, InvoiceStatus? Status);

/// <summary>An invoice with what other modules own: the number and the hotel of its booking, the guest's name.</summary>
public record InvoiceView(Invoice Invoice, long BookingNumber, Guid HotelId, string? GuestName);

/// <summary>
/// Invoices and payments (FR-31 – FR-33, UC-18). The first payment of a booking before check-in opens its invoice with
/// a line per night (FR-31); payments, service lines and voids change an invoice only under the lock of its row
/// (listing 12.2), in a transaction that is repeated after a transient failure. An invoice keeps only its booking
/// (3NF): the hotel scope (FR-02) is that of the booking, read through the contract of «Бронювання».
/// </summary>
public class InvoiceService(
    ZatyshokDbContext db,
    IHotelScope scope,
    IBookingDirectory bookings,
    IGuestDirectory guests,
    IRoomCatalog catalog,
    ICurrentUser currentUser,
    KnownHotels knownHotels,
    TimeProvider time,
    ILogger<InvoiceService> logger)
{
    // A booking before check-in may be prepaid (FR-33); a checked-in one always has its invoice already.
    private static readonly string[] PrepaidStatuses = [BookingInfo.New, BookingInfo.Confirmed, BookingInfo.CheckedIn];

    public async Task<PagedList<InvoiceView>> ListAsync(InvoiceFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.Invoices.AsNoTracking();
        if ((filter.HotelId ?? scope.HotelId) is { } hotelId)
        {
            scope.EnsureIncludes(hotelId);
            var bookingIds = (await bookings.GetHotelBookingIdsAsync(hotelId, cancellationToken)).ToArray();
            query = query.Where(i => bookingIds.Contains(i.BookingId));
        }

        if (filter.BookingId is { } bookingId)
        {
            query = query.Where(i => i.BookingId == bookingId);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(i => i.Status == status);
        }

        var invoices = await query
            .OrderByDescending(i => i.OpenedAtUtc)
            .ThenByDescending(i => i.Number)
            .ToPagedListAsync(page, cancellationToken);

        return new PagedList<InvoiceView>(await ToViewsAsync(invoices.Items, cancellationToken), invoices.Page, invoices.PageSize, invoices.TotalCount);
    }

    public async Task<InvoiceView> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var invoice = await db.Invoices.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken) ?? throw NotFound();
        await FindBookingAsync(invoice.BookingId, NotFound, cancellationToken);
        return (await ToViewsAsync([invoice], cancellationToken)).Single();
    }

    /// <summary>
    /// Records a payment or a refund (FR-33, UC-18). The first payment of a new, confirmed or checked-in booking opens
    /// its invoice (FR-31); a payment above the balance and a refund above the paid sum are rejected (UC-18 A1).
    /// </summary>
    public async Task<InvoiceView> RecordPaymentAsync(PaymentData data, CancellationToken cancellationToken)
    {
        // A few minutes for the clock of the operator's computer; a later time is a mistake of the date.
        if (data.PaidAtUtc > Now().AddMinutes(5))
        {
            throw new InvalidRequestException(nameof(PaymentData.PaidAtUtc), "Час платежу не може бути пізнішим за поточний.");
        }

        var booking = await FindBookingAsync(data.BookingId, () => new NotFoundException("Бронювання не знайдено."), cancellationToken);
        var author = Author();

        // The same id in every repetition: a repetition after a failed commit finds the payment instead of adding it twice.
        var paymentId = Guid.NewGuid();
        var invoice = await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var invoice = await InvoiceLock.FindInvoiceIdAsync(db, booking.Id, ct) is { } invoiceId
                    ? await InvoiceLock.LockAndLoadAsync(db, invoiceId, ct)
                    : Open(booking, data.Kind);
                knownHotels.Remember(invoice.Id, booking.HotelId);

                invoice.AddPayment(data.Kind, data.Method, data.Amount, data.PaidAtUtc, Text.OrNull(data.Note), author, Now(), paymentId);
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.IsUniqueViolation("UX_Invoices_BookingId_NotVoided"))
                {
                    // Two first payments at once: the other one has opened the invoice (FR-31: one per booking).
                    throw new DomainException("Рахунок цього бронювання щойно відкрив інший користувач. Повторіть платіж.");
                }

                return invoice;
            },
            ct => db.Payments.AnyAsync(p => p.Id == paymentId, ct),
            cancellationToken);

        logger.LogInformation(
            "{Kind} {PaymentId} of {Amount} recorded in invoice {InvoiceId} of booking {BookingId}.",
            data.Kind, paymentId, data.Amount, invoice.Id, booking.Id);
        return await GetAsync(invoice.Id, cancellationToken);
    }

    /// <summary>A wrong payment is voided by an accountant with a reason (UC-18 A2); it no longer counts.</summary>
    public async Task<InvoiceView> VoidPaymentAsync(Guid paymentId, string reason, CancellationToken cancellationToken)
    {
        var invoiceId = await db.Payments.AsNoTracking().Where(p => p.Id == paymentId).Select(p => (Guid?)p.InvoiceId).SingleOrDefaultAsync(cancellationToken)
                        ?? throw new NotFoundException("Платіж не знайдено.");
        await ChangeAsync(
            invoiceId,
            invoice => invoice.VoidPayment(paymentId, reason, Author(), Now()),
            ct => db.Payments.AnyAsync(p => p.Id == paymentId && p.VoidedAtUtc != null, ct),
            () => new NotFoundException("Платіж не знайдено."),
            cancellationToken);

        logger.LogInformation("Payment {PaymentId} of invoice {InvoiceId} voided.", paymentId, invoiceId);
        return await GetAsync(invoiceId, cancellationToken);
    }

    /// <summary>A wrong invoice is voided by an accountant with a reason (table 6.1, UC-18 A2); the booking may get a new one.</summary>
    public async Task<InvoiceView> VoidAsync(Guid id, string reason, CancellationToken cancellationToken)
    {
        await ChangeAsync(
            id,
            invoice => invoice.Void(reason, Author(), Now()),
            ct => db.Invoices.AnyAsync(i => i.Id == id && i.Status == InvoiceStatus.Voided, ct),
            NotFound,
            cancellationToken);

        logger.LogInformation("Invoice {InvoiceId} voided.", id);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Adds a service line from the catalog (FR-32, UC-18) to an invoice that is not closed yet. The catalog price may
    /// be overridden; the audit log keeps both.
    /// </summary>
    public async Task<InvoiceView> AddServiceAsync(Guid id, ServiceLineData data, CancellationToken cancellationToken)
    {
        var service = await catalog.FindServiceAsync(data.ServiceId, cancellationToken)
                      ?? throw new InvalidRequestException(nameof(ServiceLineData.ServiceId), "Послугу не знайдено в довіднику.");
        if (!service.IsActive)
        {
            throw new DomainException($"Послугу «{service.Name}» деактивовано: до рахунків вона не додається.");
        }

        var itemId = Guid.NewGuid();
        await ChangeAsync(
            id,
            (invoice, hotel) =>
            {
                var serviceDate = data.ServiceDate ?? hotel.Today;
                invoice.AddItem(service.Id, service.Name, serviceDate, data.Quantity, data.UnitPrice ?? service.Price, Author(), Now()).Id = itemId;
            },
            ct => db.InvoiceItems.AnyAsync(i => i.Id == itemId, ct),
            NotFound,
            cancellationToken);

        logger.LogInformation("Service {ServiceId} added to invoice {InvoiceId} as line {ItemId}.", service.Id, id, itemId);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>A wrong service line is removed (UC-18); if the invoice becomes overpaid, the difference is refunded.</summary>
    public async Task RemoveItemAsync(Guid id, Guid itemId, CancellationToken cancellationToken)
    {
        await ChangeAsync(
            id,
            invoice => invoice.RemoveItem(itemId),
            ct => db.InvoiceItems.AllAsync(i => i.Id != itemId, ct),
            NotFound,
            cancellationToken);

        logger.LogInformation("Line {ItemId} removed from invoice {InvoiceId}.", itemId, id);
    }

    // The first payment opens the invoice of the booking (FR-31): a line per night at the prices of the booking.
    private Invoice Open(BookingInfo booking, PaymentKind kind)
    {
        if (kind == PaymentKind.Refund)
        {
            throw new DomainException("У бронювання немає рахунку: повертати нічого.");
        }

        if (!PrepaidStatuses.Contains(booking.Status))
        {
            throw new DomainException("Передоплату приймають лише за новим, підтвердженим або поточним бронюванням.");
        }

        var invoice = new Invoice(booking.Id, booking.CorporateClientId, booking.Nights, Now());
        db.Invoices.Add(invoice);
        return invoice;
    }

    private Task ChangeAsync(
        Guid id, Action<Invoice> change, Func<CancellationToken, Task<bool>> verifySucceeded, Func<NotFoundException> notFound, CancellationToken cancellationToken)
        => ChangeAsync(id, (invoice, _) => change(invoice), verifySucceeded, notFound, cancellationToken);

    // One change of an invoice under the lock of its row, in a transaction repeated after a transient failure.
    private async Task ChangeAsync(
        Guid id,
        Action<Invoice, HotelInfo> change,
        Func<CancellationToken, Task<bool>> verifySucceeded,
        Func<NotFoundException> notFound,
        CancellationToken cancellationToken)
    {
        var bookingId = await db.Invoices.AsNoTracking().Where(i => i.Id == id).Select(i => (Guid?)i.BookingId).SingleOrDefaultAsync(cancellationToken)
                        ?? throw notFound();
        var booking = await FindBookingAsync(bookingId, notFound, cancellationToken);
        var hotel = await catalog.FindHotelAsync(booking.HotelId, cancellationToken) ?? throw new NotFoundException("Готель не знайдено.");
        knownHotels.Remember(id, booking.HotelId);

        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var invoice = await InvoiceLock.LockAndLoadAsync(db, id, ct);
                change(invoice, hotel);
                await db.SaveChangesAsync(ct);
                return invoice;
            },
            verifySucceeded,
            cancellationToken);
    }

    /// <summary>The booking of an invoice; one of another hotel is not found (FR-02).</summary>
    private async Task<BookingInfo> FindBookingAsync(Guid bookingId, Func<NotFoundException> notFound, CancellationToken cancellationToken)
    {
        var booking = await bookings.FindBookingAsync(bookingId, cancellationToken);
        if (booking is null || !scope.Includes(booking.HotelId))
        {
            throw notFound();
        }

        knownHotels.Remember(booking.Id, booking.HotelId);
        return booking;
    }

    private async Task<IReadOnlyList<InvoiceView>> ToViewsAsync(IReadOnlyList<Invoice> invoices, CancellationToken cancellationToken)
    {
        if (invoices.Count == 0)
        {
            return [];
        }

        var bookingsById = (await bookings.GetBookingsAsync(invoices.Select(i => i.BookingId).ToList(), cancellationToken)).ToDictionary(b => b.Id);
        var names = (await guests.GetGuestsAsync(bookingsById.Values.Select(b => b.GuestId).ToList(), cancellationToken))
            .ToDictionary(g => g.Id, g => g.FullName);

        return invoices
            .Select(i =>
            {
                var booking = bookingsById[i.BookingId];
                return new InvoiceView(i, booking.Number, booking.HotelId, names.GetValueOrDefault(booking.GuestId));
            })
            .ToList();
    }

    // Only signed-in staff reach these endpoints; a payment and a void require their author (12.3.6).
    private Guid Author() => currentUser.UserId ?? throw new InvalidOperationException("A payment needs a signed-in author.");

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    private static NotFoundException NotFound() => new("Рахунок не знайдено.");
}
