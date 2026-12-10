using FluentValidation;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Infrastructure.Modules.FrontDesk;

namespace Zatyshok.Api.Modules.FrontDesk;

/// <summary>Проживання на рецепції: бронювання, гість, номер і рахунок (UC-12, UC-13).</summary>
public sealed class StayResponse
{
    /// <summary>Бронювання.</summary>
    /// <example>bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbb01</example>
    public Guid BookingId { get; init; }

    /// <summary>Номер бронювання.</summary>
    /// <example>100001</example>
    public long BookingNumber { get; init; }

    /// <summary>
    /// Стан бронювання: New, Confirmed — очікує заїзду, CheckedIn — гість проживає, Completed — виселено,
    /// Cancelled, NoShow.
    /// </summary>
    /// <example>Confirmed</example>
    public required string Status { get; init; }

    /// <summary>Готель.</summary>
    /// <example>22222222-2222-2222-2222-222222222202</example>
    public Guid HotelId { get; init; }

    /// <summary>Гість.</summary>
    public Guid GuestId { get; init; }

    /// <summary>ПІБ гостя.</summary>
    /// <example>Коваленко Олена Миколаївна</example>
    public required string GuestName { get; init; }

    /// <summary>Чи є в профілі гостя тип і номер документа, без яких заселення неможливе (FR-23).</summary>
    /// <example>true</example>
    public bool GuestHasDocument { get; init; }

    /// <summary>Категорія номера.</summary>
    public Guid RoomCategoryId { get; init; }

    /// <summary>Назва категорії.</summary>
    /// <example>Standard</example>
    public required string RoomCategoryName { get; init; }

    /// <summary>Номер, закріплений за бронюванням або в якому проживає гість.</summary>
    public Guid? RoomId { get; init; }

    /// <summary>Номер на дверях.</summary>
    /// <example>102</example>
    public string? RoomNumber { get; init; }

    /// <summary>Дата заїзду.</summary>
    /// <example>2027-03-10</example>
    public DateOnly CheckInDate { get; init; }

    /// <summary>Дата виїзду.</summary>
    /// <example>2027-03-12</example>
    public DateOnly CheckOutDate { get; init; }

    /// <summary>Кількість гостей.</summary>
    /// <example>1</example>
    public int GuestsCount { get; init; }

    /// <summary>Вартість проживання, грн.</summary>
    /// <example>4400.00</example>
    public decimal TotalPrice { get; init; }

    /// <summary>Рахунок; немає — ще не відкритий (його відкриває передоплата або заселення).</summary>
    public StayInvoiceResponse? Invoice { get; init; }

    /// <summary>
    /// Лише в заїздах панелі (UC-21): чи чекає на гостя прибраний номер — закріплений за бронюванням або вільний
    /// номер заброньованої категорії, якого не забирають заїзди вище в списку. В інших місцях — порожньо.
    /// </summary>
    /// <example>true</example>
    public bool? HasReadyRoom { get; init; }

    internal static StayResponse From(StayView view) => new()
    {
        BookingId = view.BookingId,
        BookingNumber = view.BookingNumber,
        Status = view.Status,
        HotelId = view.HotelId,
        GuestId = view.GuestId,
        GuestName = view.GuestName,
        GuestHasDocument = view.GuestHasDocument,
        RoomCategoryId = view.RoomCategoryId,
        RoomCategoryName = view.RoomCategoryName,
        RoomId = view.RoomId,
        RoomNumber = view.RoomNumber,
        CheckInDate = view.CheckInDate,
        CheckOutDate = view.CheckOutDate,
        GuestsCount = view.GuestsCount,
        TotalPrice = view.TotalPrice,
        Invoice = view.Invoice is null ? null : StayInvoiceResponse.From(view.Invoice),
        HasReadyRoom = view.HasReadyRoom,
    };
}

/// <summary>Підсумок рахунку проживання (UC-13, крок 2); позиції і платежі — у `GET /api/v1/invoices/{id}`.</summary>
public sealed class StayInvoiceResponse
{
    /// <summary>Рахунок.</summary>
    /// <example>cccccccc-cccc-cccc-cccc-cccccccccc01</example>
    public Guid Id { get; init; }

    /// <summary>Стан оплати: Open, PartiallyPaid або Paid.</summary>
    /// <example>PartiallyPaid</example>
    public required string Status { get; init; }

    /// <summary>Сума рахунку, грн.</summary>
    /// <example>4400.00</example>
    public decimal Total { get; init; }

    /// <summary>Сплачено, грн.</summary>
    /// <example>2200.00</example>
    public decimal Paid { get; init; }

    /// <summary>Залишок до сплати, грн; від'ємний — переплата, яку повертають платежем-поверненням.</summary>
    /// <example>2200.00</example>
    public decimal Balance { get; init; }

    /// <summary>Чи закрито рахунок під час виселення.</summary>
    public bool IsClosed { get; init; }

    internal static StayInvoiceResponse From(StayInvoice invoice) => new()
    {
        Id = invoice.Id,
        Status = invoice.Status,
        Total = invoice.Total,
        Paid = invoice.Paid,
        Balance = invoice.Balance,
        IsClosed = invoice.IsClosed,
    };
}

/// <summary>Номер, у який можна заселити гостя бронювання (UC-12, крок 2 і А1).</summary>
public sealed class RoomOptionResponse
{
    /// <summary>Номер.</summary>
    /// <example>33333333-3333-3333-3333-333333330101</example>
    public Guid Id { get; init; }

    /// <summary>Номер на дверях.</summary>
    /// <example>102</example>
    public required string Number { get; init; }

    /// <summary>Поверх.</summary>
    /// <example>2</example>
    public int Floor { get; init; }

    /// <summary>Категорія номера.</summary>
    public Guid RoomCategoryId { get; init; }

    /// <summary>Назва категорії.</summary>
    /// <example>Standard</example>
    public required string RoomCategoryName { get; init; }

    /// <summary>
    /// Стан: Free — вільний, Reserved — закріплений за цим бронюванням, Dirty — заброньованої категорії, чекає
    /// прибирання.
    /// </summary>
    /// <example>Free</example>
    public required string Status { get; init; }

    /// <summary>false — номер іншої категорії: заселення за тарифом заброньованої (UC-12 А1).</summary>
    /// <example>true</example>
    public bool IsBookedCategory { get; init; }

    /// <summary>Чи закріплено номер за цим бронюванням.</summary>
    public bool IsReservedForThisBooking { get; init; }

    internal static RoomOptionResponse From(RoomOption option) => new()
    {
        Id = option.Id,
        Number = option.Number,
        Floor = option.Floor,
        RoomCategoryId = option.RoomCategoryId,
        RoomCategoryName = option.RoomCategoryName,
        Status = option.Status,
        IsBookedCategory = option.IsBookedCategory,
        IsReservedForThisBooking = option.IsReservedForThisBooking,
    };
}

/// <summary>Панель рецепції готелю на його поточну дату (FR-22, UC-21).</summary>
public sealed class FrontDeskDashboardResponse
{
    /// <summary>Готель.</summary>
    /// <example>22222222-2222-2222-2222-222222222201</example>
    public Guid HotelId { get; init; }

    /// <summary>Назва готелю.</summary>
    /// <example>Затишок Київ</example>
    public required string HotelName { get; init; }

    /// <summary>Поточна дата готелю.</summary>
    /// <example>2026-12-08</example>
    public DateOnly Today { get; init; }

    /// <summary>Заїзди: підтверджені бронювання з датою заїзду сьогодні або раніше, ще не заселені.</summary>
    public required IReadOnlyList<StayResponse> Arrivals { get; init; }

    /// <summary>Виїзди: проживання, дата виїзду яких настала.</summary>
    public required IReadOnlyList<StayResponse> Departures { get; init; }

    /// <summary>Усі гості, які проживають, за номерами.</summary>
    public required IReadOnlyList<StayResponse> InHouse { get; init; }

    /// <summary>Кількість активних номерів за станами: Free, Reserved, Occupied, Dirty, OutOfOrder.</summary>
    public required IReadOnlyDictionary<string, int> RoomsByStatus { get; init; }

    internal static FrontDeskDashboardResponse From(DashboardView view) => new()
    {
        HotelId = view.HotelId,
        HotelName = view.HotelName,
        Today = view.Today,
        Arrivals = view.Arrivals.Select(StayResponse.From).ToList(),
        Departures = view.Departures.Select(StayResponse.From).ToList(),
        InHouse = view.InHouse.Select(StayResponse.From).ToList(),
        RoomsByStatus = view.RoomsByStatus,
    };
}

/// <summary>Закріплення номера за бронюванням у день заїзду (FR-19).</summary>
public sealed class AssignRoomRequest
{
    /// <summary>Вільний номер заброньованої категорії в готелі бронювання.</summary>
    /// <example>33333333-3333-3333-3333-333333330101</example>
    public Guid RoomId { get; init; }
}

/// <summary>Заселення (FR-19, UC-12).</summary>
public sealed class CheckInRequest
{
    /// <summary>
    /// Номер: закріплений за бронюванням, вільний заброньованої категорії або вільний іншої категорії (апгрейд за
    /// тарифом заброньованої, UC-12 А1).
    /// </summary>
    /// <example>33333333-3333-3333-3333-333333330101</example>
    public Guid RoomId { get; init; }

    /// <summary>Коментар до апгрейду для історії бронювання, до 500 символів.</summary>
    public string? Comment { get; init; }
}

/// <summary>Виселення (FR-20, UC-13).</summary>
public sealed class CheckOutRequest
{
    /// <summary>
    /// Виселити із заборгованістю: лише від імені менеджера готелю (UC-13 А2). Інакше виселення з неоплаченим залишком
    /// відхиляється.
    /// </summary>
    /// <example>false</example>
    public bool ConfirmDebt { get; init; }

    /// <summary>
    /// Під час дострокового виїзду залишити в рахунку невикористані ночі (за правилами готелю). Типово — ні: дата
    /// виїзду стає сьогоднішньою, рахунок перераховується, переплату повертають (UC-13 А1).
    /// </summary>
    /// <example>false</example>
    public bool KeepUnusedNights { get; init; }
}

/// <summary>Rules of <see cref="AssignRoomRequest"/>.</summary>
public sealed class AssignRoomRequestValidator : RequestValidator<AssignRoomRequest>
{
    /// <summary>Creates the rules.</summary>
    public AssignRoomRequestValidator()
    {
        RuleFor(r => r.RoomId)
            .NotEmpty().WithMessage("Оберіть номер.");
    }
}

/// <summary>Rules of <see cref="CheckInRequest"/>.</summary>
public sealed class CheckInRequestValidator : RequestValidator<CheckInRequest>
{
    /// <summary>Creates the rules.</summary>
    public CheckInRequestValidator()
    {
        RuleFor(r => r.RoomId)
            .NotEmpty().WithMessage("Оберіть номер.");
        RuleFor(r => r.Comment)
            .MaximumLength(500).WithMessage("Коментар має бути не довшим за 500 символів.");
    }
}
