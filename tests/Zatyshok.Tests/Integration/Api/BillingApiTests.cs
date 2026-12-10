using System.Net;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Audit;
using Zatyshok.Api.Modules.Billing;
using Zatyshok.Api.Modules.Bookings;
using Zatyshok.Api.Modules.Rooms;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>
/// /api/v1/invoices and /api/v1/payments (FR-31 – FR-33, UC-18): the prepayment that opens the invoice, the balance,
/// refunds, service lines, voids by the accountant, the lines that follow changed dates, the invoice lock and the
/// hotel scope.
/// </summary>
[Trait("Category", "Integration")]
public class BillingApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Invoices = "/api/v1/invoices";
    private const string Payments = "/api/v1/payments";

    [Fact]
    public async Task FirstPaymentOpensTheInvoiceWithALinePerNightAndGoesToTheBookingHistory()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel, nights: 2);

        var response = await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, method = "Card", amount = 2000m, note = "Передоплата" });
        var invoice = await response.ReadAsync<InvoiceResponse>(HttpStatusCode.Created);
        var card = await (await api.Client.GetAsync($"/api/v1/bookings/{booking.Id}")).ReadAsync<BookingResponse>();

        Assert.Equal($"{Invoices}/{invoice.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(
            (booking.Id, booking.Number, hotel.Hotel.Id, "Петренко Іван", InvoiceStatus.PartiallyPaid, 5000m, 2000m, 3000m),
            (invoice.BookingId, invoice.BookingNumber, invoice.HotelId, invoice.GuestName, invoice.Status, invoice.Total, invoice.Paid, invoice.Balance));
        Assert.True(invoice.Number > 100000);
        Assert.Equal(
            [(InvoiceItemKind.Accommodation, booking.CheckInDate, 2500m), (InvoiceItemKind.Accommodation, booking.CheckInDate.AddDays(1), 2500m)],
            invoice.Items.Select(i => (i.Kind, i.ServiceDate, i.Amount)));
        var payment = Assert.Single(invoice.Payments);
        Assert.Equal((PaymentKind.Payment, PaymentMethod.Card, 2000m, "Передоплата", TestAuthentication.UserId), (payment.Kind, payment.Method, payment.Amount, payment.Note, payment.CreatedByUserId));

        var record = Assert.Single(card.History, h => h.EventType == BookingHistoryEventType.PaymentRecorded);
        Assert.Equal(("2000.00", "Платіж, платіжна картка", TestAuthentication.UserId), (record.NewValue, record.Comment, record.AuthorUserId));
    }

    [Fact]
    public async Task PaymentAboveTheBalanceIsRejectedAndAFullOneMakesTheInvoicePaid()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel, nights: 2);
        await PayAsync(booking.Id, 3000m);

        var tooMuch = await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, method = "Cash", amount = 2000.01m });
        var paid = await PayAsync(booking.Id, 2000m);

        Assert.Equal("Сума платежу перевищує залишок за рахунком.", (await Problem.ReadAsync(tooMuch, HttpStatusCode.Conflict)).Detail);
        Assert.Equal((InvoiceStatus.Paid, 0m, 2), (paid.Status, paid.Balance, paid.Payments.Count));
    }

    [Fact]
    public async Task RefundNeedsAnInvoiceAndCannotExceedThePaidSum()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel);

        var withoutInvoice = await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, kind = "Refund", method = "Cash", amount = 100m });
        await PayAsync(booking.Id, 1000m);
        var tooMuch = await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, kind = "Refund", method = "Cash", amount = 1000.01m });
        var refunded = await (await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, kind = "Refund", method = "Cash", amount = 400m }))
            .ReadAsync<InvoiceResponse>(HttpStatusCode.Created);

        Assert.Equal("У бронювання немає рахунку: повертати нічого.", (await Problem.ReadAsync(withoutInvoice, HttpStatusCode.Conflict)).Detail);
        Assert.Equal("Сума повернення перевищує сплачену суму.", (await Problem.ReadAsync(tooMuch, HttpStatusCode.Conflict)).Detail);
        Assert.Equal((600m, 1900m, InvoiceStatus.PartiallyPaid), (refunded.Paid, refunded.Balance, refunded.Status));
    }

    [Fact]
    public async Task ChangedDatesOfAPrepaidBookingMoveItsInvoiceLines()
    {
        // FR-31: the nights of the invoice follow the booking in the transaction of the change (table 9.7).
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel, nights: 2);
        var invoice = await PayAsync(booking.Id, 1000m);

        var newCheckIn = booking.CheckInDate.AddDays(1);
        await (await api.Client.PutJsonAsync($"/api/v1/bookings/{booking.Id}", new
        {
            checkIn = newCheckIn,
            checkOut = newCheckIn.AddDays(3),
            roomCategoryId = hotel.Category.Id,
            guestsCount = 1,
        })).AssertStatusAsync(HttpStatusCode.OK);
        var changed = await GetAsync(invoice.Id);

        Assert.Equal([newCheckIn, newCheckIn.AddDays(1), newCheckIn.AddDays(2)], changed.Items.Select(i => i.ServiceDate));
        Assert.Equal((7500m, 1000m, InvoiceStatus.PartiallyPaid), (changed.Total, changed.Paid, changed.Status));
    }

    [Fact]
    public async Task ServiceLineTakesTheCatalogPriceAndOnlyServiceLinesAreRemoved()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel);
        var paid = await PayAsync(booking.Id, 2500m);
        var breakfast = await (await api.Client.GetAsync($"/api/v1/services/{Seed.Breakfast}")).ReadAsync<ServiceResponse>();

        var response = await api.Client.PostJsonAsync($"{Invoices}/{paid.Id}/items", new { serviceId = Seed.Breakfast, quantity = 2 });
        var withService = await response.ReadAsync<InvoiceResponse>(HttpStatusCode.Created);
        var line = Assert.Single(withService.Items, i => i.Kind == InvoiceItemKind.Service);
        var custom = await (await api.Client.PostJsonAsync($"{Invoices}/{paid.Id}/items", new { serviceId = Seed.Breakfast, unitPrice = 0m, serviceDate = booking.CheckInDate }))
            .ReadAsync<InvoiceResponse>(HttpStatusCode.Created);
        var accommodation = withService.Items.First(i => i.Kind == InvoiceItemKind.Accommodation);
        var removeNight = await api.Client.DeleteAsync($"{Invoices}/{paid.Id}/items/{accommodation.Id}");
        await (await api.Client.DeleteAsync($"{Invoices}/{paid.Id}/items/{line.Id}")).AssertStatusAsync(HttpStatusCode.NoContent);
        var afterRemoval = await GetAsync(paid.Id);

        Assert.Equal(InvoiceStatus.Paid, paid.Status);
        Assert.Equal((breakfast.Name, 2, breakfast.Price, hotel.Today), (line.Description, line.Quantity, line.UnitPrice, line.ServiceDate));
        Assert.Equal((InvoiceStatus.PartiallyPaid, 2500m + 2 * breakfast.Price), (withService.Status, withService.Total));
        Assert.Contains(custom.Items, i => i.Kind == InvoiceItemKind.Service && i.UnitPrice == 0m && i.ServiceDate == booking.CheckInDate);
        Assert.Equal("Позиції проживання змінюються лише разом з ночами бронювання.", (await Problem.ReadAsync(removeNight, HttpStatusCode.Conflict)).Detail);
        Assert.Equal((2500m, InvoiceStatus.Paid), (afterRemoval.Total, afterRemoval.Status));
    }

    [Fact]
    public async Task AccountantVoidsAPaymentAndTheInvoiceAndTheNextPaymentOpensANewOne()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel);
        var invoice = await PayAsync(booking.Id, 1000m);
        var paymentId = Assert.Single(invoice.Payments).Id;

        var withoutPayment = await (await api.Client.PostJsonAsync($"{Payments}/{paymentId}/void", new { reason = "Внесено двічі" })).ReadAsync<InvoiceResponse>();
        var again = await api.Client.PostJsonAsync($"{Payments}/{paymentId}/void", new { reason = "Ще раз" });
        var voided = await (await api.Client.PostJsonAsync($"{Invoices}/{invoice.Id}/void", new { reason = "Помилковий рахунок" })).ReadAsync<InvoiceResponse>();
        var payToVoided = await api.Client.PostJsonAsync($"{Invoices}/{invoice.Id}/items", new { serviceId = Seed.Breakfast });
        var next = await PayAsync(booking.Id, 500m);

        var voidedPayment = Assert.Single(withoutPayment.Payments);
        Assert.Equal((true, "Внесено двічі", TestAuthentication.UserId), (voidedPayment.IsVoided, voidedPayment.VoidReason, voidedPayment.VoidedByUserId));
        Assert.Equal((InvoiceStatus.Open, 0m), (withoutPayment.Status, withoutPayment.Paid));
        Assert.Equal("Платіж уже анульовано.", (await Problem.ReadAsync(again, HttpStatusCode.Conflict)).Detail);
        Assert.Equal((InvoiceStatus.Voided, "Помилковий рахунок"), (voided.Status, voided.VoidReason));
        Assert.Equal("Рахунок: дію «додати позицію» заборонено в стані «анульований».", (await Problem.ReadAsync(payToVoided, HttpStatusCode.Conflict)).Detail);
        Assert.NotEqual(invoice.Id, next.Id);
        Assert.Equal(2, (await ListAsync($"bookingId={booking.Id}")).Items.Count);
    }

    [Fact]
    public async Task OnlyTheAccountantVoidsAndTheReceptionistRecordsPayments()
    {
        var receptionist = await api.SignInAsync("receptionist@zatyshok.ua");
        var accountant = await api.SignInAsync("accountant@zatyshok.ua");
        var housekeeper = await api.SignInAsync("housekeeper@zatyshok.ua");
        var seeded = DevelopmentDataSeeder.InvoiceId(1);

        await Problem.ReadAsync(await receptionist.PostJsonAsync($"{Payments}/{DevelopmentDataSeeder.PaymentId(1)}/void", new { reason = "Помилка" }), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await receptionist.PostJsonAsync($"{Invoices}/{seeded}/void", new { reason = "Помилка" }), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await accountant.PostJsonAsync($"{Invoices}/{seeded}/items", new { serviceId = Seed.Breakfast }), HttpStatusCode.Forbidden);
        await Problem.ReadAsync(await housekeeper.GetAsync(Invoices), HttpStatusCode.Forbidden);
        await (await accountant.GetAsync($"{Invoices}/{seeded}")).AssertStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CancelledBookingTakesNoPrepayment()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel);
        await (await api.Client.PostJsonAsync($"/api/v1/bookings/{booking.Id}/cancel", new { reason = "Гість передумав" })).AssertStatusAsync(HttpStatusCode.OK);

        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, method = "Cash", amount = 100m }), HttpStatusCode.Conflict);

        Assert.Equal("Передоплату приймають лише за новим, підтвердженим або поточним бронюванням.", problem.Detail);
        Assert.Empty((await ListAsync($"bookingId={booking.Id}")).Items);
    }

    [Fact]
    public async Task TwoPaymentsAtOnceDoNotOverpayTheInvoice()
    {
        // Listing 12.2: the second payment waits for the lock of the invoice row and sees the first one.
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel, nights: 2);
        await PayAsync(booking.Id, 1000m);

        var responses = await Task.WhenAll(
            api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, method = "Card", amount = 3000m }),
            api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, method = "Cash", amount = 3000m }));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
        Assert.Equal(4000m, (await ListAsync($"bookingId={booking.Id}")).Items.Single().Paid);
    }

    [Fact]
    public async Task PaymentIsAuditedWithTheHotelOfTheBooking()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel);
        var invoice = await PayAsync(booking.Id, 700m);
        var paymentId = Assert.Single(invoice.Payments).Id;

        var payment = Assert.Single((await (await api.Client.GetAsync($"/api/v1/audit-logs?entityType=Payment&entityId={paymentId}"))
            .ReadAsync<PagedResponse<AuditLogResponse>>()).Items);
        var opened = Assert.Single((await (await api.Client.GetAsync($"/api/v1/audit-logs?entityType=Invoice&entityId={invoice.Id}"))
            .ReadAsync<PagedResponse<AuditLogResponse>>()).Items);

        Assert.Equal((AuditAction.Create, hotel.Hotel.Id), (payment.Action, payment.HotelId));
        Assert.Equal((AuditAction.Create, hotel.Hotel.Id), (opened.Action, opened.HotelId));
    }

    [Fact]
    public async Task UserOfOneHotelSeesOnlyItsInvoices()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel);
        var invoice = await PayAsync(booking.Id, 100m);
        var kyivOnly = api.CreateClientForHotel(Seed.Kyiv);

        await Problem.ReadAsync(await kyivOnly.GetAsync($"{Invoices}/{invoice.Id}"), HttpStatusCode.NotFound);
        await Problem.ReadAsync(await kyivOnly.GetAsync($"{Invoices}?hotelId={hotel.Hotel.Id}"), HttpStatusCode.Forbidden);
        Assert.Equal("Бронювання не знайдено.", (await Problem.ReadAsync(
            await kyivOnly.PostJsonAsync(Payments, new { bookingId = booking.Id, method = "Cash", amount = 100m }), HttpStatusCode.NotFound)).Detail);
        await Problem.ReadAsync(await kyivOnly.PostJsonAsync($"{Invoices}/{invoice.Id}/items", new { serviceId = Seed.Breakfast }), HttpStatusCode.NotFound);
        Assert.Equal(100m, (await GetAsync(invoice.Id)).Paid);
    }

    [Fact]
    public async Task PaymentFieldsAreValidated()
    {
        var hotel = await CreateHotelAsync();
        var booking = await BookAsync(hotel);

        var missing = await Problem.ReadAsync(await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, amount = 10.001m }), HttpStatusCode.BadRequest);
        var future = await Problem.ReadAsync(
            await api.Client.PostJsonAsync(Payments, new { bookingId = booking.Id, method = "Cash", amount = 10m, paidAtUtc = DateTime.UtcNow.AddDays(1) }),
            HttpStatusCode.BadRequest);

        Assert.Equal("Вкажіть спосіб оплати.", Assert.Single(missing.Errors!["method"]));
        Assert.Equal("Сума має бути з точністю до копійки (не більше двох знаків після коми).", Assert.Single(missing.Errors!["amount"]));
        Assert.Equal("Час платежу не може бути пізнішим за поточний.", Assert.Single(future.Errors!["paidAtUtc"]));
    }

    [Fact]
    public async Task SeededInvoiceHasThePrepaymentOfTheFirstNight()
    {
        var invoice = await GetAsync(DevelopmentDataSeeder.InvoiceId(1));
        var card = await (await api.Client.GetAsync($"/api/v1/bookings/{Seed.ConfirmedLvivBooking}")).ReadAsync<BookingResponse>();

        var payment = Assert.Single(invoice.Payments);
        Assert.Equal((Seed.ConfirmedLvivBooking, InvoiceStatus.PartiallyPaid, PaymentMethod.BankTransfer), (invoice.BookingId, invoice.Status, payment.Method));
        Assert.Equal(invoice.Items[0].Amount, payment.Amount);
        Assert.Contains(card.History, h => h.EventType == BookingHistoryEventType.PaymentRecorded && h.Comment == "Платіж, безготівковий переказ");
    }

    private async Task<BookingResponse> BookAsync(TestHotel hotel, int nights = 1)
    {
        var checkIn = hotel.Today.AddDays(5);
        return await (await api.Client.PostJsonAsync("/api/v1/bookings", new
        {
            hotelId = hotel.Hotel.Id,
            roomCategoryId = hotel.Category.Id,
            guestId = hotel.Guest.Id,
            checkIn,
            checkOut = checkIn.AddDays(nights),
            guestsCount = 1,
            source = "Phone",
            confirmedByGuest = true,
        })).ReadAsync<BookingResponse>(HttpStatusCode.Created);
    }

    private async Task<InvoiceResponse> PayAsync(Guid bookingId, decimal amount)
        => await (await api.Client.PostJsonAsync(Payments, new { bookingId, method = "Card", amount })).ReadAsync<InvoiceResponse>(HttpStatusCode.Created);

    private async Task<InvoiceResponse> GetAsync(Guid id)
        => await (await api.Client.GetAsync($"{Invoices}/{id}")).ReadAsync<InvoiceResponse>();

    private async Task<PagedResponse<InvoiceResponse>> ListAsync(string query)
        => await (await api.Client.GetAsync($"{Invoices}?{query}")).ReadAsync<PagedResponse<InvoiceResponse>>();

    private async Task<TestHotel> CreateHotelAsync()
    {
        await using var db = api.CreateDbContext();
        return await TestData.CreateHotelAsync(db);
    }
}
