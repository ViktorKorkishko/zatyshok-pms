using FluentValidation;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Billing;
using Zatyshok.Infrastructure.Modules.Billing;

namespace Zatyshok.Api.Modules.Billing;

/// <summary>Рахунок проживання з позиціями і платежами (FR-31 – FR-33).</summary>
public sealed class InvoiceResponse
{
    /// <summary>Ідентифікатор рахунку.</summary>
    /// <example>cccccccc-cccc-cccc-cccc-cccccccccc01</example>
    public Guid Id { get; init; }

    /// <summary>Номер рахунку для друку (FR-34).</summary>
    /// <example>100001</example>
    public long Number { get; init; }

    /// <summary>Бронювання.</summary>
    /// <example>bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01</example>
    public Guid BookingId { get; init; }

    /// <summary>Номер бронювання.</summary>
    /// <example>100001</example>
    public long BookingNumber { get; init; }

    /// <summary>Готель бронювання.</summary>
    /// <example>22222222-2222-2222-2222-222222222202</example>
    public Guid HotelId { get; init; }

    /// <summary>ПІБ гостя.</summary>
    /// <example>Коваленко Олена Миколаївна</example>
    public string? GuestName { get; init; }

    /// <summary>Корпоративний клієнт, який оплачує проживання (FR-26).</summary>
    public Guid? CorporateClientId { get; init; }

    /// <summary>
    /// Стан оплати: Open — відкритий, PartiallyPaid — частково оплачений, Paid — оплачений, Voided — анульований.
    /// </summary>
    /// <example>PartiallyPaid</example>
    public InvoiceStatus Status { get; init; }

    /// <summary>Сума рахунку, грн: усі позиції.</summary>
    /// <example>4400.00</example>
    public decimal Total { get; init; }

    /// <summary>Сплачено, грн: активні платежі мінус повернення.</summary>
    /// <example>2200.00</example>
    public decimal Paid { get; init; }

    /// <summary>Залишок до сплати, грн; від'ємний — переплата, яку повертають платежем-поверненням.</summary>
    /// <example>2200.00</example>
    public decimal Balance { get; init; }

    /// <summary>Коли відкрито, UTC.</summary>
    public DateTime OpenedAtUtc { get; init; }

    /// <summary>Чи закрито рахунок під час виселення: нові позиції не додаються (FR-20).</summary>
    public bool IsClosed { get; init; }

    /// <summary>Коли закрито, UTC.</summary>
    public DateTime? ClosedAtUtc { get; init; }

    /// <summary>Коли анульовано, UTC.</summary>
    public DateTime? VoidedAtUtc { get; init; }

    /// <summary>Бухгалтер, який анулював рахунок.</summary>
    public Guid? VoidedByUserId { get; init; }

    /// <summary>Причина анулювання.</summary>
    public string? VoidReason { get; init; }

    /// <summary>Позиції: проживання по ночах, потім послуги.</summary>
    public required IReadOnlyList<InvoiceItemResponse> Items { get; init; }

    /// <summary>Платежі й повернення за часом оплати.</summary>
    public required IReadOnlyList<PaymentResponse> Payments { get; init; }

    internal static InvoiceResponse From(InvoiceView view)
    {
        var invoice = view.Invoice;
        return new InvoiceResponse
        {
            Id = invoice.Id,
            Number = invoice.Number,
            BookingId = invoice.BookingId,
            BookingNumber = view.BookingNumber,
            HotelId = view.HotelId,
            GuestName = view.GuestName,
            CorporateClientId = invoice.CorporateClientId,
            Status = invoice.Status,
            Total = invoice.GetTotal(),
            Paid = invoice.GetPaidAmount(),
            Balance = invoice.GetBalance(),
            OpenedAtUtc = invoice.OpenedAtUtc,
            IsClosed = invoice.IsClosed,
            ClosedAtUtc = invoice.ClosedAtUtc,
            VoidedAtUtc = invoice.VoidedAtUtc,
            VoidedByUserId = invoice.VoidedByUserId,
            VoidReason = invoice.VoidReason,
            Items = invoice.Items
                .OrderBy(i => i.Kind)
                .ThenBy(i => i.ServiceDate)
                .ThenBy(i => i.CreatedAtUtc)
                .Select(InvoiceItemResponse.From)
                .ToList(),
            Payments = invoice.Payments
                .OrderBy(p => p.PaidAtUtc)
                .ThenBy(p => p.CreatedAtUtc)
                .Select(PaymentResponse.From)
                .ToList(),
        };
    }
}

/// <summary>Позиція рахунку: ніч проживання або послуга.</summary>
public sealed class InvoiceItemResponse
{
    /// <summary>Ідентифікатор позиції.</summary>
    public Guid Id { get; init; }

    /// <summary>Accommodation — ніч проживання, Service — послуга з довідника.</summary>
    /// <example>Accommodation</example>
    public InvoiceItemKind Kind { get; init; }

    /// <summary>Послуга з довідника (для послуги).</summary>
    public Guid? ServiceId { get; init; }

    /// <summary>Назва на момент додавання.</summary>
    /// <example>Проживання</example>
    public required string Description { get; init; }

    /// <summary>Ніч проживання або дата послуги.</summary>
    /// <example>2027-03-10</example>
    public DateOnly ServiceDate { get; init; }

    /// <summary>Кількість; для ночі — 1.</summary>
    /// <example>1</example>
    public int Quantity { get; init; }

    /// <summary>Ціна за одиницю, грн.</summary>
    /// <example>2200.00</example>
    public decimal UnitPrice { get; init; }

    /// <summary>Сума позиції, грн.</summary>
    /// <example>2200.00</example>
    public decimal Amount { get; init; }

    /// <summary>Хто додав; null — система (ночі проживання).</summary>
    public Guid? CreatedByUserId { get; init; }

    /// <summary>Коли додано, UTC.</summary>
    public DateTime CreatedAtUtc { get; init; }

    internal static InvoiceItemResponse From(InvoiceItem item) => new()
    {
        Id = item.Id,
        Kind = item.Kind,
        ServiceId = item.ServiceId,
        Description = item.Description,
        ServiceDate = item.ServiceDate,
        Quantity = item.Quantity,
        UnitPrice = item.UnitPrice,
        Amount = item.Quantity * item.UnitPrice,
        CreatedByUserId = item.CreatedByUserId,
        CreatedAtUtc = item.CreatedAtUtc,
    };
}

/// <summary>Платіж або повернення (FR-33).</summary>
public sealed class PaymentResponse
{
    /// <summary>Ідентифікатор платежу.</summary>
    /// <example>dddddddd-dddd-dddd-dddd-dddddddddd01</example>
    public Guid Id { get; init; }

    /// <summary>Payment — платіж, Refund — повернення.</summary>
    /// <example>Payment</example>
    public PaymentKind Kind { get; init; }

    /// <summary>Cash — готівка, Card — платіжна картка, BankTransfer — безготівковий переказ.</summary>
    /// <example>BankTransfer</example>
    public PaymentMethod Method { get; init; }

    /// <summary>Сума, грн; завжди додатна, також для повернення.</summary>
    /// <example>2200.00</example>
    public decimal Amount { get; init; }

    /// <summary>Коли сплачено, UTC.</summary>
    public DateTime PaidAtUtc { get; init; }

    /// <summary>Примітка.</summary>
    /// <example>Передоплата першої ночі за договором</example>
    public string? Note { get; init; }

    /// <summary>Хто вніс.</summary>
    public Guid CreatedByUserId { get; init; }

    /// <summary>Коли внесено, UTC.</summary>
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>Чи анульовано: анульований платіж не враховується.</summary>
    public bool IsVoided { get; init; }

    /// <summary>Коли анульовано, UTC.</summary>
    public DateTime? VoidedAtUtc { get; init; }

    /// <summary>Бухгалтер, який анулював платіж.</summary>
    public Guid? VoidedByUserId { get; init; }

    /// <summary>Причина анулювання.</summary>
    public string? VoidReason { get; init; }

    internal static PaymentResponse From(Payment payment) => new()
    {
        Id = payment.Id,
        Kind = payment.Kind,
        Method = payment.Method,
        Amount = payment.Amount,
        PaidAtUtc = payment.PaidAtUtc,
        Note = payment.Note,
        CreatedByUserId = payment.CreatedByUserId,
        CreatedAtUtc = payment.CreatedAtUtc,
        IsVoided = payment.IsVoided,
        VoidedAtUtc = payment.VoidedAtUtc,
        VoidedByUserId = payment.VoidedByUserId,
        VoidReason = payment.VoidReason,
    };
}

/// <summary>Новий платіж або повернення за бронюванням (FR-33, UC-18).</summary>
public sealed class NewPaymentRequest
{
    /// <summary>Бронювання; перший платіж до заселення відкриває його рахунок (FR-31).</summary>
    /// <example>bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb02</example>
    public Guid BookingId { get; init; }

    /// <summary>Payment — платіж (типово), Refund — повернення переплати.</summary>
    /// <example>Payment</example>
    public PaymentKind Kind { get; init; } = PaymentKind.Payment;

    /// <summary>Cash — готівка, Card — платіжна картка, BankTransfer — безготівковий переказ.</summary>
    /// <example>Card</example>
    public PaymentMethod? Method { get; init; }

    /// <summary>Сума, грн: більша за нуль, з точністю до копійки; платіж — не більший за залишок.</summary>
    /// <example>3000.00</example>
    public decimal? Amount { get; init; }

    /// <summary>Коли сплачено, UTC; не вказано — зараз. Не пізніше поточного часу.</summary>
    public DateTime? PaidAtUtc { get; init; }

    /// <summary>Примітка, до 500 символів.</summary>
    /// <example>Передоплата першої ночі</example>
    public string? Note { get; init; }

    // The validator has checked that the required values are there.
    internal PaymentData ToData(DateTime nowUtc)
        => new(BookingId, Kind, Method!.Value, Amount!.Value, PaidAtUtc?.ToUniversalTime() ?? nowUtc, Note);
}

/// <summary>Нова позиція послуги (FR-32).</summary>
public sealed class NewServiceLineRequest
{
    /// <summary>Послуга з довідника.</summary>
    /// <example>88888888-8888-8888-8888-888888888801</example>
    public Guid ServiceId { get; init; }

    /// <summary>Кількість, від 1 до 100.</summary>
    /// <example>2</example>
    public int Quantity { get; init; } = 1;

    /// <summary>Ціна за одиницю, грн; не вказано — ціна з довідника. Змінена ціна фіксується в журналі аудиту.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>Дата послуги; не вказано — поточна дата готелю.</summary>
    public DateOnly? ServiceDate { get; init; }

    internal ServiceLineData ToData() => new(ServiceId, Quantity, UnitPrice, ServiceDate);
}

/// <summary>Анулювання рахунку або платежу (UC-18 А2).</summary>
public sealed class VoidRequest
{
    /// <summary>Причина, до 500 символів; обов'язкова.</summary>
    /// <example>Платіж внесено двічі помилково</example>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>Фільтри списку рахунків.</summary>
public sealed class InvoiceListQuery : PageQuery
{
    /// <summary>Готель; користувач готелю бачить лише свій (інший дає 403).</summary>
    public Guid? HotelId { get; init; }

    /// <summary>Бронювання.</summary>
    public Guid? BookingId { get; init; }

    /// <summary>Стан: Open, PartiallyPaid, Paid або Voided.</summary>
    public InvoiceStatus? Status { get; init; }

    internal InvoiceFilter ToFilter() => new(HotelId, BookingId, Status);
}

/// <summary>Rules of <see cref="NewPaymentRequest"/>.</summary>
public sealed class NewPaymentRequestValidator : RequestValidator<NewPaymentRequest>
{
    /// <summary>Creates the rules.</summary>
    public NewPaymentRequestValidator()
    {
        RuleFor(p => p.BookingId)
            .NotEmpty().WithMessage("Вкажіть бронювання.");
        RuleFor(p => p.Kind)
            .IsInEnum().WithMessage("Тип платежу — Payment або Refund.");
        RuleFor(p => p.Method)
            .NotNull().WithMessage("Вкажіть спосіб оплати.");
        RuleFor(p => p.Amount)
            .NotNull().WithMessage("Вкажіть суму.")
            .GreaterThan(0).WithMessage("Сума має бути більшою за нуль.")
            .MoneyAmount("Сума");
        RuleFor(p => p.Note)
            .MaximumLength(500).WithMessage("Примітка має бути не довшою за 500 символів.");
    }
}

/// <summary>Rules of <see cref="NewServiceLineRequest"/>.</summary>
public sealed class NewServiceLineRequestValidator : RequestValidator<NewServiceLineRequest>
{
    /// <summary>Creates the rules.</summary>
    public NewServiceLineRequestValidator()
    {
        RuleFor(l => l.ServiceId)
            .NotEmpty().WithMessage("Оберіть послугу.");
        RuleFor(l => l.Quantity)
            .InclusiveBetween(1, 100).WithMessage("Кількість — від 1 до 100.");
        RuleFor(l => l.UnitPrice)
            .GreaterThanOrEqualTo(0).WithMessage("Ціна не може бути від'ємною.")
            .MoneyAmount("Ціна");
    }
}

/// <summary>Rules of <see cref="VoidRequest"/>.</summary>
public sealed class VoidRequestValidator : RequestValidator<VoidRequest>
{
    /// <summary>Creates the rules.</summary>
    public VoidRequestValidator()
    {
        RuleFor(v => v.Reason)
            .NotEmpty().WithMessage("Вкажіть причину анулювання.")
            .MaximumLength(500).WithMessage("Причина має бути не довшою за 500 символів.");
    }
}

/// <summary>Rules of <see cref="InvoiceListQuery"/>.</summary>
public sealed class InvoiceListQueryValidator : RequestValidator<InvoiceListQuery>
{
    /// <summary>Creates the rules.</summary>
    public InvoiceListQueryValidator()
    {
        Include(new PageQueryValidator());
    }
}
