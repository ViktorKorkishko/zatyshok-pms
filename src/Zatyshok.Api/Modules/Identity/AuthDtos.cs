using System.Text.RegularExpressions;
using FluentValidation;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Api.Modules.Identity;

/// <summary>Облікові дані для входу (FR-01).</summary>
public sealed class LoginRequest
{
    /// <summary>Електронна пошта облікового запису; регістр не важливий.</summary>
    /// <example>receptionist@zatyshok.ua</example>
    public string Email { get; init; } = string.Empty;

    /// <summary>Пароль.</summary>
    /// <example>Zatyshok2026!</example>
    public string Password { get; init; } = string.Empty;
}

/// <summary>Токен оновлення, отриманий під час входу або попереднього оновлення.</summary>
public sealed class RefreshTokenRequest
{
    /// <summary>Токен оновлення.</summary>
    /// <example>q3xS0n2l8Rr4m9VwJp1kTgC7yHbEoUfXzA5dLiN6sQ0</example>
    public string RefreshToken { get; init; } = string.Empty;
}

/// <summary>Сесія: токен доступу для заголовка Authorization і токен оновлення для його поновлення.</summary>
public sealed class SessionResponse
{
    /// <summary>Токен доступу (JWT): заголовок <c>Authorization: Bearer …</c> кожного запиту.</summary>
    public required string AccessToken { get; init; }

    /// <summary>Коли токен доступу перестане діяти, UTC: за 15 хвилин після видачі.</summary>
    public required DateTime AccessTokenExpiresAtUtc { get; init; }

    /// <summary>Токен оновлення: обмінюється на нову пару токенів через <c>POST /api/v1/auth/refresh</c>, один раз.</summary>
    public required string RefreshToken { get; init; }

    /// <summary>
    /// Коли сесія завершиться, якщо її не оновити, UTC: для персоналу за 30 хвилин бездіяльності, але не пізніше
    /// 12 годин після входу; для гостя за 30 днів після входу (NFR-07).
    /// </summary>
    public required DateTime RefreshTokenExpiresAtUtc { get; init; }

    /// <summary>Користувач сесії.</summary>
    public required SignedInUserResponse User { get; init; }
}

/// <summary>Користувач, який увійшов: роль та область видимості визначають доступні дії (FR-02).</summary>
public sealed class SignedInUserResponse
{
    /// <summary>Ідентифікатор облікового запису.</summary>
    /// <example>77777777-7777-7777-7777-777777777702</example>
    public required Guid Id { get; init; }

    /// <summary>Електронна пошта.</summary>
    /// <example>receptionist@zatyshok.ua</example>
    public required string Email { get; init; }

    /// <summary>Код ролі.</summary>
    /// <example>Receptionist</example>
    public required string Role { get; init; }

    /// <summary>Роль персоналу: вхід у робоче місце персоналу; для гостя — false.</summary>
    /// <example>true</example>
    public required bool IsStaff { get; init; }

    /// <summary>Готель ролі, прив'язаної до готелю; null — уся мережа.</summary>
    /// <example>22222222-2222-2222-2222-222222222201</example>
    public Guid? HotelId { get; init; }

    /// <summary>ПІБ співробітника; для гостя — null.</summary>
    /// <example>Мельник Оксана Петрівна</example>
    public string? FullName { get; init; }

    /// <summary>Тимчасовий пароль: до його зміни доступна лише зміна пароля (UC-10).</summary>
    /// <example>false</example>
    public required bool MustChangePassword { get; init; }

    internal static SignedInUserResponse From(SignedInUser user) => new()
    {
        Id = user.UserId,
        Email = user.Email,
        Role = user.RoleCode,
        IsStaff = user.IsStaff,
        HotelId = user.HotelId,
        FullName = user.FullName,
        MustChangePassword = user.MustChangePassword,
    };
}

/// <summary>Checks of <see cref="LoginRequest"/>.</summary>
public sealed class LoginRequestValidator : RequestValidator<LoginRequest>
{
    /// <summary>Both values are required; the password length is not checked, so the answer does not hint at it.</summary>
    public LoginRequestValidator()
    {
        RuleFor(r => r.Email).NotEmpty().WithMessage("Вкажіть електронну пошту.").MaximumLength(256);
        RuleFor(r => r.Password).NotEmpty().WithMessage("Вкажіть пароль.").MaximumLength(PasswordPolicy.MaxLength);
    }
}

/// <summary>Checks of <see cref="RefreshTokenRequest"/>.</summary>
public sealed class RefreshTokenRequestValidator : RequestValidator<RefreshTokenRequest>
{
    /// <summary>The token is required and short.</summary>
    public RefreshTokenRequestValidator()
    {
        RuleFor(r => r.RefreshToken).NotEmpty().WithMessage("Вкажіть токен оновлення.").MaximumLength(100);
    }
}

/// <summary>Реєстрація гостя на порталі (UC-01, крок 2).</summary>
public sealed class RegisterGuestRequest
{
    /// <summary>Електронна пошта: логін і адреса для листів.</summary>
    /// <example>maria.bondarenko@example.com</example>
    public string Email { get; init; } = string.Empty;

    /// <summary>Пароль, щонайменше 8 символів. Повторне введення перевіряє клієнт.</summary>
    /// <example>Kvitka-2027</example>
    public string Password { get; init; } = string.Empty;

    /// <summary>Прізвище.</summary>
    /// <example>Бондаренко</example>
    public string LastName { get; init; } = string.Empty;

    /// <summary>Ім'я.</summary>
    /// <example>Марія</example>
    public string FirstName { get; init; } = string.Empty;

    /// <summary>Телефон, від 7 до 15 цифр, можна з «+» на початку; пробіли, дужки й дефіси допускаються.</summary>
    /// <example>+380 50 765 43 21</example>
    public string Phone { get; init; } = string.Empty;

    /// <summary>Згода на обробку персональних даних: без неї реєстрація неможлива (NFR-09).</summary>
    /// <example>true</example>
    public bool PersonalDataConsent { get; init; }
}

/// <summary>Реєстрацію прийнято: обліковий запис чекає підтвердження пошти.</summary>
public sealed class RegistrationResponse
{
    /// <summary>Пошта, на яку надіслано лист з посиланням.</summary>
    /// <example>maria.bondarenko@example.com</example>
    public required string Email { get; init; }

    /// <summary>До якого часу діє посилання, UTC: 24 години після реєстрації (UC-01 А2).</summary>
    public required DateTime ConfirmationLinkExpiresAtUtc { get; init; }
}

/// <summary>Токен з посилання в листі підтвердження пошти.</summary>
public sealed class ConfirmEmailRequest
{
    /// <summary>Значення параметра token з посилання.</summary>
    /// <example>Jx0m3HkVd2pQ8sLw5nT1yRb7cZ4fGa9eUi6oKqEhXlM</example>
    public string Token { get; init; } = string.Empty;
}

/// <summary>Запит на відновлення забутого пароля (UC-03, крок 1).</summary>
public sealed class ForgotPasswordRequest
{
    /// <summary>Електронна пошта облікового запису.</summary>
    /// <example>ivan.petrenko@example.com</example>
    public string Email { get; init; } = string.Empty;
}

/// <summary>Новий пароль за посиланням з листа відновлення (UC-03, крок 3).</summary>
public sealed class ResetPasswordRequest
{
    /// <summary>Значення параметра token з посилання.</summary>
    /// <example>Jx0m3HkVd2pQ8sLw5nT1yRb7cZ4fGa9eUi6oKqEhXlM</example>
    public string Token { get; init; } = string.Empty;

    /// <summary>Новий пароль: щонайменше 10 символів для персоналу, 8 для гостя.</summary>
    /// <example>Novyi-Parol-2027</example>
    public string NewPassword { get; init; } = string.Empty;
}

/// <summary>Зміна пароля користувачем, що увійшов, зокрема тимчасового (UC-10).</summary>
public sealed class ChangePasswordRequest
{
    /// <summary>Поточний (або тимчасовий) пароль.</summary>
    /// <example>Zatyshok2026!</example>
    public string CurrentPassword { get; init; } = string.Empty;

    /// <summary>Новий пароль: щонайменше 10 символів для персоналу, 8 для гостя; не такий, як поточний.</summary>
    /// <example>Novyi-Parol-2027</example>
    public string NewPassword { get; init; } = string.Empty;
}

/// <summary>Checks of <see cref="RegisterGuestRequest"/>; the lengths are those of identity.Users and guests.Guests.</summary>
public sealed partial class RegisterGuestRequestValidator : RequestValidator<RegisterGuestRequest>
{
    /// <summary>Creates the rules.</summary>
    public RegisterGuestRequestValidator()
    {
        RuleFor(r => r.Email)
            .NotEmpty().WithMessage("Вкажіть електронну пошту.")
            .MaximumLength(256).WithMessage("Електронна пошта має бути не довшою за 256 символів.")
            .EmailAddress().WithMessage("Вкажіть коректну електронну пошту.");
        RuleFor(r => r.Password)
            .Must(password => PasswordPolicy.Check(password, isStaff: false) is null)
            .WithMessage(r => PasswordPolicy.Check(r.Password, isStaff: false));
        RuleFor(r => r.LastName)
            .NotEmpty().WithMessage("Вкажіть прізвище.")
            .MaximumLength(100).WithMessage("Прізвище має бути не довшим за 100 символів.");
        RuleFor(r => r.FirstName)
            .NotEmpty().WithMessage("Вкажіть ім'я.")
            .MaximumLength(100).WithMessage("Ім'я має бути не довшим за 100 символів.");

        // The same format as in a guest profile; the Guests module keeps the phone without spaces, dashes and brackets.
        RuleFor(r => r.Phone)
            .NotEmpty().WithMessage("Вкажіть телефон.")
            .MaximumLength(32).WithMessage("Телефон має бути не довшим за 32 символи.")
            .Must(phone => string.IsNullOrWhiteSpace(phone) || PhoneNumber().IsMatch(PhoneSeparators().Replace(phone, string.Empty)))
            .WithMessage("Телефон — від 7 до 15 цифр, можна з «+» на початку, наприклад +380671234567.");
        RuleFor(r => r.PersonalDataConsent)
            .Equal(true).WithMessage("Без згоди на обробку персональних даних реєстрація неможлива.");
    }

    [GeneratedRegex(@"^\+?[0-9]{7,15}$")]
    private static partial Regex PhoneNumber();

    [GeneratedRegex(@"[\s\-()]")]
    private static partial Regex PhoneSeparators();
}

/// <summary>Checks of <see cref="ConfirmEmailRequest"/>.</summary>
public sealed class ConfirmEmailRequestValidator : RequestValidator<ConfirmEmailRequest>
{
    /// <summary>The token is required and short.</summary>
    public ConfirmEmailRequestValidator()
    {
        RuleFor(r => r.Token).NotEmpty().WithMessage("Вкажіть токен з посилання.").MaximumLength(100);
    }
}

/// <summary>Checks of <see cref="ForgotPasswordRequest"/>.</summary>
public sealed class ForgotPasswordRequestValidator : RequestValidator<ForgotPasswordRequest>
{
    /// <summary>A well-formed email is required.</summary>
    public ForgotPasswordRequestValidator()
    {
        RuleFor(r => r.Email)
            .NotEmpty().WithMessage("Вкажіть електронну пошту.")
            .MaximumLength(256).WithMessage("Електронна пошта має бути не довшою за 256 символів.")
            .EmailAddress().WithMessage("Вкажіть коректну електронну пошту.");
    }
}

/// <summary>Checks of <see cref="ResetPasswordRequest"/>; the minimum length depends on the role and is checked by the service.</summary>
public sealed class ResetPasswordRequestValidator : RequestValidator<ResetPasswordRequest>
{
    /// <summary>Creates the rules.</summary>
    public ResetPasswordRequestValidator()
    {
        RuleFor(r => r.Token).NotEmpty().WithMessage("Вкажіть токен з посилання.").MaximumLength(100);
        RuleFor(r => r.NewPassword)
            .NotEmpty().WithMessage("Вкажіть новий пароль.")
            .MaximumLength(PasswordPolicy.MaxLength).WithMessage($"Пароль не може бути довшим за {PasswordPolicy.MaxLength} символів.");
    }
}

/// <summary>Checks of <see cref="ChangePasswordRequest"/>; the minimum length depends on the role and is checked by the service.</summary>
public sealed class ChangePasswordRequestValidator : RequestValidator<ChangePasswordRequest>
{
    /// <summary>Creates the rules.</summary>
    public ChangePasswordRequestValidator()
    {
        RuleFor(r => r.CurrentPassword)
            .NotEmpty().WithMessage("Вкажіть поточний пароль.")
            .MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(r => r.NewPassword)
            .NotEmpty().WithMessage("Вкажіть новий пароль.")
            .MaximumLength(PasswordPolicy.MaxLength).WithMessage($"Пароль не може бути довшим за {PasswordPolicy.MaxLength} символів.");
    }
}
