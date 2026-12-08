using System.Diagnostics.CodeAnalysis;
using FluentValidation;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Infrastructure.Modules.Bookings;

namespace Zatyshok.Api.Modules.Bookings;

/// <summary>
/// Нове бронювання оператора для наявного профілю гостя (FR-12, UC-05). Якщо профілю немає, спершу створіть його
/// (`POST /api/v1/guests`).
/// </summary>
public sealed class NewBookingRequest
{
    /// <summary>Готель; оператор рецепції бронює лише у своєму готелі (FR-02).</summary>
    /// <example>22222222-2222-2222-2222-222222222203</example>
    public Guid HotelId { get; init; }

    /// <summary>Категорія номерів.</summary>
    /// <example>11111111-1111-1111-1111-111111111101</example>
    public Guid RoomCategoryId { get; init; }

    /// <summary>Профіль гостя (FR-23).</summary>
    /// <example>99999999-9999-9999-9999-999999999902</example>
    public Guid GuestId { get; init; }

    /// <summary>Корпоративний клієнт, якщо проживання оплачує організація (FR-26); необов'язковий.</summary>
    /// <example>aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaa01</example>
    public Guid? CorporateClientId { get; init; }

    /// <summary>Дата заїзду: календарна дата готелю (NFR-20), не раніше поточної дати готелю.</summary>
    /// <example>2027-05-30</example>
    public DateOnly? CheckIn { get; init; }

    /// <summary>Дата виїзду: пізніше дати заїзду, щонайбільше через 30 ночей.</summary>
    /// <example>2027-06-02</example>
    public DateOnly? CheckOut { get; init; }

    /// <summary>Кількість гостей: від 1 до місткості категорії.</summary>
    /// <example>2</example>
    public int? GuestsCount { get; init; }

    /// <summary>Джерело бронювання: Phone — телефон, Email — пошта, WalkIn — особисто, Agency — агенція.</summary>
    /// <example>Phone</example>
    public BookingSource? Source { get; init; }

    /// <summary>Побажання (поверх, тип ліжка), до 1000 символів.</summary>
    /// <example>Тихий номер, подалі від ліфта</example>
    public string? Wishes { get; init; }

    /// <summary>
    /// «Підтверджено гостем»: бронювання одразу стає підтвердженим і гостю надсилається лист. Інакше воно
    /// залишається новим до підтвердження (FR-13) і номерів не утримує.
    /// </summary>
    /// <example>true</example>
    public bool ConfirmedByGuest { get; init; }

    // The validator has checked that the required values are there.
    internal NewBookingData ToData() => new(
        HotelId, RoomCategoryId, GuestId, CorporateClientId, CheckIn!.Value, CheckOut!.Value, GuestsCount!.Value, Source!.Value, Wishes, ConfirmedByGuest);
}

/// <summary>
/// Нові значення змінюваних полів бронювання (FR-14). Замінює всі ці поля, тож передайте й ті, що не змінюються.
/// Готель і гість бронювання не змінюються.
/// </summary>
public sealed class BookingChangeRequest
{
    /// <summary>Дата заїзду; нова дата — не раніше поточної дати готелю.</summary>
    /// <example>2027-05-30</example>
    public DateOnly? CheckIn { get; init; }

    /// <summary>Дата виїзду: пізніше дати заїзду, щонайбільше через 30 ночей.</summary>
    /// <example>2027-06-03</example>
    public DateOnly? CheckOut { get; init; }

    /// <summary>Категорія номерів; нова категорія — лише діюча.</summary>
    /// <example>11111111-1111-1111-1111-111111111101</example>
    public Guid RoomCategoryId { get; init; }

    /// <summary>Кількість гостей: від 1 до місткості категорії.</summary>
    /// <example>2</example>
    public int? GuestsCount { get; init; }

    /// <summary>Побажання, до 1000 символів; порожнє значення їх прибирає.</summary>
    /// <example>Тихий номер</example>
    public string? Wishes { get; init; }

    internal BookingChangeData ToData() => new(CheckIn!.Value, CheckOut!.Value, RoomCategoryId, GuestsCount!.Value, Wishes);
}

/// <summary>Скасування бронювання оператором (FR-15, UC-07).</summary>
public sealed class CancelBookingRequest
{
    /// <summary>Причина скасування, до 500 символів; записується в історію бронювання.</summary>
    /// <example>Гість змінив плани поїздки</example>
    public string Reason { get; init; } = string.Empty;
}

/// <summary>Бронювання в списку (FR-18).</summary>
public class BookingSummaryResponse
{
    /// <summary>For the JSON serializer of clients and tests.</summary>
    public BookingSummaryResponse()
    {
    }

    /// <summary>The fields of a booking read by the service, with the names of other modules.</summary>
    [SetsRequiredMembers]
    private protected BookingSummaryResponse(BookingView view)
    {
        var booking = view.Booking;
        Id = booking.Id;
        Number = booking.Number;
        Status = booking.Status;
        HotelId = booking.HotelId;
        HotelName = view.HotelName;
        RoomCategoryId = booking.RoomCategoryId;
        RoomCategoryName = view.RoomCategoryName;
        GuestId = booking.GuestId;
        GuestName = view.GuestName;
        CorporateClientId = booking.CorporateClientId;
        CorporateClientName = view.CorporateClientName;
        RoomId = booking.RoomId;
        CheckInDate = booking.CheckInDate;
        CheckOutDate = booking.CheckOutDate;
        NightCount = booking.CheckOutDate.DayNumber - booking.CheckInDate.DayNumber;
        GuestsCount = booking.GuestsCount;
        Source = booking.Source;
        TotalPrice = booking.TotalPrice;
        FreeCancellationUntilUtc = booking.FreeCancellationUntilUtc;
        CreatedAtUtc = booking.CreatedAtUtc;
        UpdatedAtUtc = booking.UpdatedAtUtc;
    }

    /// <summary>Ідентифікатор бронювання.</summary>
    public Guid Id { get; init; }

    /// <summary>Номер бронювання, який бачить гість.</summary>
    /// <example>100001</example>
    public long Number { get; init; }

    /// <summary>
    /// Статус (рисунок 6.1): New — нове, Confirmed — підтверджене, CheckedIn — гість заселений, Completed —
    /// завершене, Cancelled — скасоване, NoShow — неявка.
    /// </summary>
    /// <example>Confirmed</example>
    public BookingStatus Status { get; init; }

    /// <summary>Готель.</summary>
    /// <example>22222222-2222-2222-2222-222222222203</example>
    public Guid HotelId { get; init; }

    /// <summary>Назва готелю.</summary>
    /// <example>Затишок Одеса</example>
    public required string HotelName { get; init; }

    /// <summary>Категорія номерів.</summary>
    /// <example>11111111-1111-1111-1111-111111111101</example>
    public Guid RoomCategoryId { get; init; }

    /// <summary>Назва категорії.</summary>
    /// <example>Standard</example>
    public required string RoomCategoryName { get; init; }

    /// <summary>Профіль гостя.</summary>
    /// <example>99999999-9999-9999-9999-999999999902</example>
    public Guid GuestId { get; init; }

    /// <summary>Прізвище, ім'я та по батькові гостя.</summary>
    /// <example>Коваленко Олена Миколаївна</example>
    public required string GuestName { get; init; }

    /// <summary>Корпоративний клієнт.</summary>
    public Guid? CorporateClientId { get; init; }

    /// <summary>Назва корпоративного клієнта.</summary>
    public string? CorporateClientName { get; init; }

    /// <summary>Призначений номер: з'являється в день заїзду (FR-19) або під час заселення.</summary>
    public Guid? RoomId { get; init; }

    /// <summary>Дата заїзду.</summary>
    /// <example>2027-05-30</example>
    public DateOnly CheckInDate { get; init; }

    /// <summary>Дата виїзду.</summary>
    /// <example>2027-06-02</example>
    public DateOnly CheckOutDate { get; init; }

    /// <summary>Кількість ночей.</summary>
    /// <example>3</example>
    public int NightCount { get; init; }

    /// <summary>Кількість гостей.</summary>
    /// <example>2</example>
    public int GuestsCount { get; init; }

    /// <summary>Джерело: Portal — портал, Phone — телефон, Email — пошта, WalkIn — особисто, Agency — агенція.</summary>
    /// <example>Phone</example>
    public BookingSource Source { get; init; }

    /// <summary>Вартість проживання в гривнях: сума цін ночей (FR-08).</summary>
    /// <example>6000.00</example>
    public decimal TotalPrice { get; init; }

    /// <summary>До цього моменту (UTC) гість може скасувати бронювання сам (FR-15).</summary>
    /// <example>2027-05-29T15:00:00Z</example>
    public DateTime FreeCancellationUntilUtc { get; init; }

    /// <summary>Коли бронювання створено, UTC.</summary>
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>Коли бронювання востаннє змінено, UTC.</summary>
    public DateTime? UpdatedAtUtc { get; init; }

    internal static BookingSummaryResponse From(BookingView view) => new(view);
}

/// <summary>Картка бронювання (FR-18): усі дані, ночі з цінами й історія змін (FR-17).</summary>
public sealed class BookingResponse : BookingSummaryResponse
{
    /// <summary>For the JSON serializer of clients and tests.</summary>
    public BookingResponse()
    {
    }

    [SetsRequiredMembers]
    private BookingResponse(BookingView view)
        : base(view)
    {
        var booking = view.Booking;
        GuestPhone = view.GuestPhone;
        GuestEmail = view.GuestEmail;
        Wishes = booking.Wishes;
        CancellationReason = booking.CancellationReason;
        CheckedInAtUtc = booking.CheckedInAtUtc;
        CheckedOutAtUtc = booking.CheckedOutAtUtc;
        Nights = booking.Nights.OrderBy(n => n.Night).Select(n => new BookingNightResponse { Night = n.Night, Price = n.Price }).ToList();
        // Records of one operation share the time (creation and confirmation by the guest, several changed
        // fields), so the kind of the record orders them: creation, then fields, then the status.
        History = booking.History
            .OrderBy(h => h.OccurredAtUtc)
            .ThenBy(h => h.EventType)
            .ThenBy(h => h.FieldName, StringComparer.Ordinal)
            .Select(h => BookingHistoryResponse.From(h, view.AuthorNames))
            .ToList();
        Letters = view.Letters.Select(BookingLetterResponse.From).ToList();
    }

    /// <summary>Телефон гостя.</summary>
    /// <example>+380501112233</example>
    public string? GuestPhone { get; init; }

    /// <summary>Електронна пошта гостя: на неї надходять листи про бронювання (FR-39).</summary>
    /// <example>olena.kovalenko@example.com</example>
    public string? GuestEmail { get; init; }

    /// <summary>Побажання.</summary>
    /// <example>Тихий номер, подалі від ліфта</example>
    public string? Wishes { get; init; }

    /// <summary>Причина скасування.</summary>
    public string? CancellationReason { get; init; }

    /// <summary>Коли гостя заселено, UTC.</summary>
    public DateTime? CheckedInAtUtc { get; init; }

    /// <summary>Коли гостя виселено, UTC.</summary>
    public DateTime? CheckedOutAtUtc { get; init; }

    /// <summary>Ночі проживання з цінами на момент бронювання.</summary>
    public required IReadOnlyList<BookingNightResponse> Nights { get; init; }

    /// <summary>Історія: створення, кожна зміна поля і статусу, від найдавнішої (FR-17).</summary>
    public required IReadOnlyList<BookingHistoryResponse> History { get; init; }

    /// <summary>Листи гостю про це бронювання і стан їх доставки, від найдавнішого (FR-39, UC-22 А1).</summary>
    public required IReadOnlyList<BookingLetterResponse> Letters { get; init; }

    internal static new BookingResponse From(BookingView view) => new(view);
}

/// <summary>Лист гостю про бронювання (FR-39).</summary>
public sealed class BookingLetterResponse
{
    /// <summary>Що повідомляє лист: BookingConfirmed — підтвердження, BookingChanged — зміна, BookingCancelled — скасування.</summary>
    /// <example>BookingConfirmed</example>
    public required string Type { get; init; }

    /// <summary>
    /// Доставка: Pending — у черзі (зокрема чекає наступної спроби), Sent — відправлено, Failed — не доставлено після
    /// всіх спроб.
    /// </summary>
    /// <example>Sent</example>
    public required string Status { get; init; }

    /// <summary>Скільки спроб відправлення вже зроблено.</summary>
    /// <example>1</example>
    public int AttemptCount { get; init; }

    /// <summary>Коли лист поставлено в чергу, UTC.</summary>
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>Коли лист відправлено, UTC.</summary>
    public DateTime? SentAtUtc { get; init; }

    internal static BookingLetterResponse From(BookingLetter letter) => new()
    {
        Type = letter.Type,
        Status = letter.Status,
        AttemptCount = letter.AttemptCount,
        CreatedAtUtc = letter.CreatedAtUtc,
        SentAtUtc = letter.SentAtUtc,
    };
}

/// <summary>Ніч бронювання.</summary>
public sealed class BookingNightResponse
{
    /// <summary>Дата, з якої починається ніч.</summary>
    /// <example>2027-06-01</example>
    public DateOnly Night { get; init; }

    /// <summary>Ціна ночі в гривнях на момент бронювання (FR-08).</summary>
    /// <example>2400.00</example>
    public decimal Price { get; init; }
}

/// <summary>Запис історії бронювання (FR-17, UC-17).</summary>
public sealed class BookingHistoryResponse
{
    /// <summary>Коли, UTC.</summary>
    public DateTime OccurredAtUtc { get; init; }

    /// <summary>Хто: обліковий запис працівника або гостя; порожньо — система.</summary>
    public Guid? AuthorUserId { get; init; }

    /// <summary>
    /// Хто, словами (UC-17): ім'я працівника, «гість» або «система»; у бронюванні, яке бачить гість, кожен працівник —
    /// «працівник готелю».
    /// </summary>
    /// <example>Ковальчук Олена Петрівна</example>
    public required string AuthorName { get; init; }

    /// <summary>
    /// Що сталося: Created — створення, FieldChanged — зміна поля, StatusChanged — зміна статусу, PaymentRecorded —
    /// платіж або повернення в рахунку.
    /// </summary>
    /// <example>FieldChanged</example>
    public BookingHistoryEventType EventType { get; init; }

    /// <summary>Поле: CheckInDate, CheckOutDate, RoomCategoryId, GuestsCount, Wishes, TotalPrice, Status тощо.</summary>
    /// <example>CheckOutDate</example>
    public string? FieldName { get; init; }

    /// <summary>Значення до зміни: дати як 2027-06-02, суми як 6000.00, моменти в UTC.</summary>
    /// <example>2027-06-02</example>
    public string? OldValue { get; init; }

    /// <summary>Значення після зміни.</summary>
    /// <example>2027-06-03</example>
    public string? NewValue { get; init; }

    /// <summary>Пояснення: причина скасування, рішення про вищу категорію, дані платежу.</summary>
    public string? Comment { get; init; }

    internal static BookingHistoryResponse From(BookingHistory record, IReadOnlyDictionary<Guid, string> staffNames) => new()
    {
        OccurredAtUtc = record.OccurredAtUtc,
        AuthorUserId = record.AuthorUserId,
        AuthorName = record.AuthorUserId switch
        {
            null => "система",
            { } id when staffNames.TryGetValue(id, out var name) => name,
            _ => "гість",
        },
        EventType = record.EventType,
        FieldName = record.FieldName,
        OldValue = record.OldValue,
        NewValue = record.NewValue,
        Comment = record.Comment,
    };
}

/// <summary>
/// Фільтри списку бронювань (FR-18). Діапазони дат включають обидві межі. Бронювання впорядковано за датою заїзду
/// і номером.
/// </summary>
public sealed class BookingListQuery : PageQuery
{
    /// <summary>Лише бронювання цього готелю.</summary>
    /// <example>22222222-2222-2222-2222-222222222203</example>
    public Guid? HotelId { get; init; }

    /// <summary>Лише бронювання в цьому статусі.</summary>
    public BookingStatus? Status { get; init; }

    /// <summary>Заїзд не раніше цієї дати.</summary>
    public DateOnly? CheckInFrom { get; init; }

    /// <summary>Заїзд не пізніше цієї дати.</summary>
    public DateOnly? CheckInTo { get; init; }

    /// <summary>Виїзд не раніше цієї дати.</summary>
    public DateOnly? CheckOutFrom { get; init; }

    /// <summary>Виїзд не пізніше цієї дати.</summary>
    public DateOnly? CheckOutTo { get; init; }

    /// <summary>Початок прізвища гостя, без урахування регістру.</summary>
    public string? GuestLastName { get; init; }

    /// <summary>Лише бронювання з цього джерела.</summary>
    public BookingSource? Source { get; init; }

    /// <summary>Номер бронювання.</summary>
    public long? Number { get; init; }

    internal BookingFilter ToFilter() => new(HotelId, Status, CheckInFrom, CheckInTo, CheckOutFrom, CheckOutTo, GuestLastName, Source, Number);
}

/// <summary>
/// Rules of <see cref="NewBookingRequest"/> that need no data. The rules that need the database (the check-in not
/// before the hotel's current date, the guests within the capacity of the category) are checked by the service,
/// which answers 400 in the same format.
/// </summary>
public sealed class NewBookingRequestValidator : RequestValidator<NewBookingRequest>
{
    /// <summary>Creates the rules.</summary>
    public NewBookingRequestValidator()
    {
        RuleFor(b => b.HotelId)
            .NotEmpty().WithMessage("Вкажіть готель.");
        RuleFor(b => b.RoomCategoryId)
            .NotEmpty().WithMessage("Вкажіть категорію номерів.");
        RuleFor(b => b.GuestId)
            .NotEmpty().WithMessage("Вкажіть профіль гостя.");
        RuleFor(b => b.CheckIn)
            .NotNull().WithMessage("Вкажіть дату заїзду.");
        RuleFor(b => b.CheckOut)
            .StayPeriod(b => b.CheckIn);
        RuleFor(b => b.GuestsCount)
            .NotNull().WithMessage("Вкажіть кількість гостей.")
            .GreaterThanOrEqualTo(1).WithMessage("Кількість гостей має бути не меншою за 1.");
        RuleFor(b => b.Source)
            .NotNull().WithMessage("Вкажіть джерело бронювання.")
            .NotEqual(BookingSource.Portal).WithMessage("Джерело «Portal» — лише для бронювань, які гість створює на порталі.");
        RuleFor(b => b.Wishes)
            .MaximumLength(1000).WithMessage("Побажання мають бути не довшими за 1000 символів.");
    }
}

/// <summary>Rules of <see cref="BookingChangeRequest"/>: every field is required, because the change replaces them all.</summary>
public sealed class BookingChangeRequestValidator : RequestValidator<BookingChangeRequest>
{
    /// <summary>Creates the rules.</summary>
    public BookingChangeRequestValidator()
    {
        RuleFor(b => b.CheckIn)
            .NotNull().WithMessage("Вкажіть дату заїзду.");
        RuleFor(b => b.CheckOut)
            .StayPeriod(b => b.CheckIn);
        RuleFor(b => b.RoomCategoryId)
            .NotEmpty().WithMessage("Вкажіть категорію номерів.");
        RuleFor(b => b.GuestsCount)
            .NotNull().WithMessage("Вкажіть кількість гостей.")
            .GreaterThanOrEqualTo(1).WithMessage("Кількість гостей має бути не меншою за 1.");
        RuleFor(b => b.Wishes)
            .MaximumLength(1000).WithMessage("Побажання мають бути не довшими за 1000 символів.");
    }
}

/// <summary>Rules of <see cref="CancelBookingRequest"/>: an operator gives the reason (FR-15).</summary>
public sealed class CancelBookingRequestValidator : RequestValidator<CancelBookingRequest>
{
    /// <summary>Creates the rules.</summary>
    public CancelBookingRequestValidator()
    {
        RuleFor(c => c.Reason)
            .NotEmpty().WithMessage("Вкажіть причину скасування.")
            .MaximumLength(500).WithMessage("Причина скасування має бути не довшою за 500 символів.");
    }
}

/// <summary>Rules of <see cref="BookingListQuery"/>.</summary>
public sealed class BookingListQueryValidator : RequestValidator<BookingListQuery>
{
    /// <summary>Creates the rules.</summary>
    public BookingListQueryValidator()
    {
        Include(new PageQueryValidator());
        RuleFor(q => q.CheckInTo)
            .Must((q, to) => q.CheckInFrom is null || to is null || to >= q.CheckInFrom)
            .WithMessage("Кінець діапазону дат заїзду не може бути раніше за його початок.");
        RuleFor(q => q.CheckOutTo)
            .Must((q, to) => q.CheckOutFrom is null || to is null || to >= q.CheckOutFrom)
            .WithMessage("Кінець діапазону дат виїзду не може бути раніше за його початок.");
        RuleFor(q => q.GuestLastName)
            .MaximumLength(100).WithMessage("Прізвище має бути не довшим за 100 символів.");
    }
}

/// <summary>The rule of a check-out date shared by the requests of a stay.</summary>
internal static class StayRules
{
    /// <summary>Required, later than the check-in and at most <see cref="AvailabilityCalculator.MaxNights"/> nights after it.</summary>
    public static IRuleBuilderOptions<T, DateOnly?> StayPeriod<T>(this IRuleBuilder<T, DateOnly?> rule, Func<T, DateOnly?> checkIn)
        => rule
            .NotNull().WithMessage("Вкажіть дату виїзду.")
            .Must((request, checkOut) => checkIn(request) is not { } from || checkOut > from)
            .WithMessage("Дата виїзду має бути пізнішою за дату заїзду.")
            .Must((request, checkOut) => checkIn(request) is not { } from || checkOut!.Value.DayNumber - from.DayNumber <= AvailabilityCalculator.MaxNights)
            .WithMessage($"Період проживання — не більше {AvailabilityCalculator.MaxNights} ночей.");
}
