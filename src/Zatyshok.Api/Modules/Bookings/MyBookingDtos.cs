using FluentValidation;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Infrastructure.Modules.Bookings;

namespace Zatyshok.Api.Modules.Bookings;

/// <summary>
/// Бронювання гостем на порталі (FR-11, UC-04, крок 4): категорію обирають з результатів пошуку
/// (`GET /api/v1/availability`). Гість — власник облікового запису, тож профіль у запиті не вказується.
/// </summary>
public sealed class GuestBookingRequest
{
    /// <summary>Готель.</summary>
    /// <example>22222222-2222-2222-2222-222222222203</example>
    public Guid HotelId { get; init; }

    /// <summary>Категорія номерів.</summary>
    /// <example>11111111-1111-1111-1111-111111111101</example>
    public Guid RoomCategoryId { get; init; }

    /// <summary>Дата заїзду, не раніше поточної дати готелю.</summary>
    /// <example>2027-05-30</example>
    public DateOnly? CheckIn { get; init; }

    /// <summary>Дата виїзду: пізніше дати заїзду, щонайбільше через 30 ночей.</summary>
    /// <example>2027-06-02</example>
    public DateOnly? CheckOut { get; init; }

    /// <summary>Кількість гостей: від 1 до місткості категорії.</summary>
    /// <example>2</example>
    public int? GuestsCount { get; init; }

    /// <summary>Побажання (поверх, тип ліжка), до 1000 символів.</summary>
    /// <example>Двоспальне ліжко, високий поверх</example>
    public string? Wishes { get; init; }

    internal GuestBookingData ToData() => new(HotelId, RoomCategoryId, CheckIn!.Value, CheckOut!.Value, GuestsCount!.Value, Wishes);
}

/// <summary>Власні бронювання гостя (FR-18): від найпізнішого заїзду до найранішого.</summary>
public sealed class MyBookingListQuery : PageQuery
{
    /// <summary>Статус бронювання.</summary>
    public BookingStatus? Status { get; init; }
}

/// <summary>Rules of <see cref="GuestBookingRequest"/>; the rules that need the database are checked by the service.</summary>
public sealed class GuestBookingRequestValidator : RequestValidator<GuestBookingRequest>
{
    /// <summary>Creates the rules.</summary>
    public GuestBookingRequestValidator()
    {
        RuleFor(b => b.HotelId)
            .NotEmpty().WithMessage("Вкажіть готель.");
        RuleFor(b => b.RoomCategoryId)
            .NotEmpty().WithMessage("Вкажіть категорію номерів.");
        RuleFor(b => b.CheckIn)
            .NotNull().WithMessage("Вкажіть дату заїзду.");
        RuleFor(b => b.CheckOut)
            .StayPeriod(b => b.CheckIn);
        RuleFor(b => b.GuestsCount)
            .NotNull().WithMessage("Вкажіть кількість гостей.")
            .GreaterThanOrEqualTo(1).WithMessage("Кількість гостей має бути не меншою за 1.");
        RuleFor(b => b.Wishes)
            .MaximumLength(1000).WithMessage("Побажання мають бути не довшими за 1000 символів.");
    }
}

/// <summary>Rules of <see cref="MyBookingListQuery"/>.</summary>
public sealed class MyBookingListQueryValidator : RequestValidator<MyBookingListQuery>
{
    /// <summary>Creates the rules.</summary>
    public MyBookingListQueryValidator()
    {
        Include(new PageQueryValidator());
    }
}
