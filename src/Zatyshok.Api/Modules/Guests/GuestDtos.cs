using System.Text.RegularExpressions;
using FluentValidation;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Infrastructure.Modules.Guests;

namespace Zatyshok.Api.Modules.Guests;

/// <summary>Поля профілю гостя (FR-23). Під час зміни замінюються всі поля, тож невказане поле стає порожнім.</summary>
public sealed class GuestRequest
{
    /// <summary>Прізвище, до 100 символів.</summary>
    /// <example>Бойко</example>
    public string LastName { get; init; } = string.Empty;

    /// <summary>Ім'я, до 100 символів.</summary>
    /// <example>Марія</example>
    public string FirstName { get; init; } = string.Empty;

    /// <summary>По батькові, до 100 символів; необов'язкове.</summary>
    /// <example>Андріївна</example>
    public string? MiddleName { get; init; }

    /// <summary>Дата народження, раніше за сьогодні; необов'язкова.</summary>
    /// <example>1992-07-21</example>
    public DateOnly? BirthDate { get; init; }

    /// <summary>Громадянство: дволітерний код країни ISO 3166-1, наприклад UA; необов'язкове.</summary>
    /// <example>UA</example>
    public string? Citizenship { get; init; }

    /// <summary>
    /// Тип документа: Passport — паспорт громадянина України (книжечка), IdCard — ID-картка, ForeignPassport —
    /// закордонний паспорт, Other — інший. Вказується разом з номером документа; обов'язковий лише під час
    /// заселення (FR-23).
    /// </summary>
    /// <example>IdCard</example>
    public DocumentType? DocumentType { get; init; }

    /// <summary>Номер документа, до 32 символів; разом з типом документа.</summary>
    /// <example>004512345</example>
    public string? DocumentNumber { get; init; }

    /// <summary>
    /// Телефон: від 7 до 15 цифр, можна з «+» на початку; пробіли, дефіси й дужки дозволені і не зберігаються.
    /// Потрібен телефон або електронна пошта.
    /// </summary>
    /// <example>+380 67 765-43-21</example>
    public string? Phone { get; init; }

    /// <summary>Електронна пошта, до 256 символів: на неї надходять листи про бронювання (FR-39).</summary>
    /// <example>maria.boiko@example.com</example>
    public string? Email { get; init; }

    /// <summary>Побажання гостя (поверх, тип ліжка), до 1000 символів.</summary>
    /// <example>Двоспальне ліжко</example>
    public string? Preferences { get; init; }

    /// <summary>Примітки персоналу, до 2000 символів; гість їх не бачить.</summary>
    /// <example>Просить рахунок на компанію.</example>
    public string? StaffNotes { get; init; }

    /// <summary>The request carries document data (NFR-09).</summary>
    internal bool HasDocument => DocumentType is not null || !string.IsNullOrWhiteSpace(DocumentNumber);

    internal GuestData ToData() => new(
        LastName, FirstName, MiddleName, BirthDate, Citizenship, DocumentType, DocumentNumber, Phone, Email, Preferences, StaffNotes);
}

/// <summary>Профіль гостя.</summary>
public sealed class GuestResponse
{
    /// <summary>Ідентифікатор профілю.</summary>
    /// <example>99999999-9999-9999-9999-999999999902</example>
    public Guid Id { get; init; }

    /// <summary>Прізвище.</summary>
    /// <example>Коваленко</example>
    public required string LastName { get; init; }

    /// <summary>Ім'я.</summary>
    /// <example>Олена</example>
    public required string FirstName { get; init; }

    /// <summary>По батькові.</summary>
    /// <example>Миколаївна</example>
    public string? MiddleName { get; init; }

    /// <summary>Прізвище, ім'я та по батькові одним рядком.</summary>
    /// <example>Коваленко Олена Миколаївна</example>
    public required string FullName { get; init; }

    /// <summary>Дата народження.</summary>
    /// <example>1988-03-14</example>
    public DateOnly? BirthDate { get; init; }

    /// <summary>Громадянство, код ISO 3166-1.</summary>
    /// <example>UA</example>
    public string? Citizenship { get; init; }

    /// <summary>Тип документа.</summary>
    /// <example>Passport</example>
    public DocumentType? DocumentType { get; init; }

    /// <summary>Номер документа.</summary>
    /// <example>МК123456</example>
    public string? DocumentNumber { get; init; }

    /// <summary>Телефон без пробілів, дефісів і дужок.</summary>
    /// <example>+380501112233</example>
    public string? Phone { get; init; }

    /// <summary>Електронна пошта в нижньому регістрі.</summary>
    /// <example>olena.kovalenko@example.com</example>
    public string? Email { get; init; }

    /// <summary>Побажання гостя.</summary>
    /// <example>Високий поверх, тихий номер</example>
    public string? Preferences { get; init; }

    /// <summary>Примітки персоналу.</summary>
    /// <example>Постійна гостя, бронює через корпоративного клієнта</example>
    public string? StaffNotes { get; init; }

    /// <summary>Чи має гість обліковий запис порталу.</summary>
    /// <example>false</example>
    public bool HasAccount { get; init; }

    /// <summary>Чи є в профілі документні дані, потрібні для заселення (FR-23).</summary>
    /// <example>true</example>
    public bool HasDocument { get; init; }

    /// <summary>Коли профіль знеособлено (UC-09); знеособлений профіль не змінюється.</summary>
    public DateTime? AnonymizedAtUtc { get; init; }

    /// <summary>Коли профіль створено, UTC.</summary>
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>Коли профіль востаннє змінено, UTC.</summary>
    public DateTime? UpdatedAtUtc { get; init; }

    /// <param name="guest">The profile.</param>
    /// <param name="withDocument">The user may see the document (NFR-09); otherwise its fields are null, HasDocument stays.</param>
    internal static GuestResponse From(Guest guest, bool withDocument = true) => new()
    {
        Id = guest.Id,
        LastName = guest.LastName,
        FirstName = guest.FirstName,
        MiddleName = guest.MiddleName,
        FullName = string.Join(' ', new[] { guest.LastName, guest.FirstName, guest.MiddleName }.Where(p => !string.IsNullOrWhiteSpace(p))),
        BirthDate = guest.BirthDate,
        Citizenship = guest.Citizenship,
        DocumentType = withDocument ? guest.DocumentType : null,
        DocumentNumber = withDocument ? guest.DocumentNumber : null,
        Phone = guest.Phone,
        Email = guest.Email,
        Preferences = guest.Preferences,
        StaffNotes = guest.StaffNotes,
        HasAccount = guest.UserId is not null,
        HasDocument = guest.HasDocument(),
        AnonymizedAtUtc = guest.AnonymizedAtUtc,
        CreatedAtUtc = guest.CreatedAtUtc,
        UpdatedAtUtc = guest.UpdatedAtUtc,
    };
}

/// <summary>
/// Пошук гостя (FR-24): за прізвищем (початок прізвища, без урахування регістру), телефоном, електронною
/// поштою або номером документа. Кілька умов поєднуються через «і»; без умов — усі профілі за алфавітом.
/// </summary>
public sealed class GuestListQuery : PageQuery
{
    /// <summary>Початок прізвища, до 100 символів, без урахування регістру.</summary>
    /// <example>Коваль</example>
    public string? LastName { get; init; }

    /// <summary>Телефон у будь-якому записі: «+380 50 111-22-33» і «+380501112233» — той самий номер.</summary>
    public string? Phone { get; init; }

    /// <summary>Електронна пошта повністю, без урахування регістру.</summary>
    public string? Email { get; init; }

    /// <summary>Номер документа повністю.</summary>
    public string? DocumentNumber { get; init; }

    internal GuestFilter ToFilter() => new(LastName, Phone, Email, DocumentNumber);
}

/// <summary>Rules of <see cref="GuestRequest"/>; the lengths are those of guests.Guests.</summary>
public sealed partial class GuestRequestValidator : RequestValidator<GuestRequest>
{
    /// <summary>Creates the rules.</summary>
    /// <param name="time">The clock: a birth date must be in the past.</param>
    public GuestRequestValidator(TimeProvider time)
    {
        RuleFor(g => g.LastName)
            .NotEmpty().WithMessage("Вкажіть прізвище гостя.")
            .MaximumLength(100).WithMessage("Прізвище має бути не довшим за 100 символів.");
        RuleFor(g => g.FirstName)
            .NotEmpty().WithMessage("Вкажіть ім'я гостя.")
            .MaximumLength(100).WithMessage("Ім'я має бути не довшим за 100 символів.");
        RuleFor(g => g.MiddleName)
            .MaximumLength(100).WithMessage("По батькові має бути не довшим за 100 символів.");

        // "Today" of UTC: the profile belongs to no hotel, and a day either way does not matter for a birth date.
        RuleFor(g => g.BirthDate)
            .Must(date => date is null || date < DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime))
            .WithMessage("Дата народження має бути раніше за сьогодні.")
            .Must(date => date is null || date.Value.Year >= 1900)
            .WithMessage("Дата народження — не раніше 1900 року.");

        RuleFor(g => g.Citizenship)
            .Must(code => string.IsNullOrWhiteSpace(code) || CountryCode().IsMatch(code.Trim()))
            .WithMessage("Громадянство — дволітерний код країни ISO 3166-1, наприклад UA.");

        RuleFor(g => g.DocumentType)
            .NotNull().When(g => !string.IsNullOrWhiteSpace(g.DocumentNumber))
            .WithMessage("Вкажіть тип документа разом з його номером.");
        RuleFor(g => g.DocumentNumber)
            .NotEmpty().When(g => g.DocumentType is not null)
            .WithMessage("Вкажіть номер документа разом з його типом.")
            .MaximumLength(32).WithMessage("Номер документа має бути не довшим за 32 символи.");

        RuleFor(g => g.Phone)
            .Must((g, phone) => !string.IsNullOrWhiteSpace(phone) || !string.IsNullOrWhiteSpace(g.Email))
            .WithMessage("Вкажіть телефон або електронну пошту гостя.")
            .MaximumLength(32).WithMessage("Телефон має бути не довшим за 32 символи.")
            .Must(phone => string.IsNullOrWhiteSpace(phone) || PhoneNumber().IsMatch(GuestContacts.NormalizePhone(phone)))
            .WithMessage("Телефон — від 7 до 15 цифр, можна з «+» на початку, наприклад +380671234567.");
        RuleFor(g => g.Email)
            .MaximumLength(256).WithMessage("Електронна пошта має бути не довшою за 256 символів.")
            .EmailAddress().WithMessage("Вкажіть коректну електронну пошту.");

        RuleFor(g => g.Preferences)
            .MaximumLength(1000).WithMessage("Побажання мають бути не довшими за 1000 символів.");
        RuleFor(g => g.StaffNotes)
            .MaximumLength(2000).WithMessage("Примітки персоналу мають бути не довшими за 2000 символів.");
    }

    [GeneratedRegex("^[A-Za-z]{2}$")]
    private static partial Regex CountryCode();

    [GeneratedRegex(@"^\+?[0-9]{7,15}$")]
    private static partial Regex PhoneNumber();
}

/// <summary>Rules of <see cref="GuestListQuery"/>.</summary>
public sealed class GuestListQueryValidator : RequestValidator<GuestListQuery>
{
    /// <summary>Creates the rules.</summary>
    public GuestListQueryValidator()
    {
        Include(new PageQueryValidator());
        RuleFor(q => q.LastName)
            .MaximumLength(100).WithMessage("Прізвище має бути не довшим за 100 символів.");
        RuleFor(q => q.Phone)
            .MaximumLength(32).WithMessage("Телефон має бути не довшим за 32 символи.");
        RuleFor(q => q.Email)
            .MaximumLength(256).WithMessage("Електронна пошта має бути не довшою за 256 символів.");
        RuleFor(q => q.DocumentNumber)
            .MaximumLength(32).WithMessage("Номер документа має бути не довшим за 32 символи.");
    }
}
