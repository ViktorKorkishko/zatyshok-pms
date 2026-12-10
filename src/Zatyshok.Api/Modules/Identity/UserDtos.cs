using FluentValidation;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Identity;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Api.Modules.Identity;

/// <summary>Новий обліковий запис співробітника (UC-10): тимчасовий пароль система надсилає на пошту.</summary>
public sealed class CreateStaffAccountRequest
{
    /// <summary>Робоча електронна пошта: логін і адреса для листа з тимчасовим паролем.</summary>
    /// <example>o.hnatiuk@zatyshok.ua</example>
    public string Email { get; init; } = string.Empty;

    /// <summary>ПІБ співробітника, до 300 символів.</summary>
    /// <example>Гнатюк Олена Василівна</example>
    public string FullName { get; init; } = string.Empty;

    /// <summary>Код ролі персоналу з <c>GET /api/v1/roles</c>.</summary>
    /// <example>Receptionist</example>
    public string Role { get; init; } = string.Empty;

    /// <summary>
    /// Готель області видимості; null — уся мережа. Оператор рецепції, покоївка, старша покоївка і менеджер
    /// готелю працюють в одному готелі, тому для них готель обов'язковий (UC-10 А1).
    /// </summary>
    /// <example>22222222-2222-2222-2222-222222222202</example>
    public Guid? HotelId { get; init; }

    internal StaffAccountData ToData() => new(FullName, Role, HotelId);
}

/// <summary>Зміна облікового запису співробітника (UC-10): ПІБ, роль і готель замінюються всі разом.</summary>
public sealed class UpdateStaffAccountRequest
{
    /// <summary>ПІБ співробітника, до 300 символів.</summary>
    /// <example>Гнатюк Олена Василівна</example>
    public string FullName { get; init; } = string.Empty;

    /// <summary>Код ролі персоналу з <c>GET /api/v1/roles</c>.</summary>
    /// <example>HotelManager</example>
    public string Role { get; init; } = string.Empty;

    /// <summary>Готель області видимості; null — уся мережа (не для ролей, прив'язаних до готелю).</summary>
    /// <example>22222222-2222-2222-2222-222222222202</example>
    public Guid? HotelId { get; init; }

    internal StaffAccountData ToData() => new(FullName, Role, HotelId);
}

/// <summary>Обліковий запис співробітника. Хеш пароля не повертається ніколи.</summary>
public sealed class StaffAccountResponse
{
    /// <summary>Ідентифікатор облікового запису.</summary>
    /// <example>77777777-7777-7777-7777-777777777702</example>
    public Guid Id { get; init; }

    /// <summary>Електронна пошта (логін).</summary>
    /// <example>receptionist@zatyshok.ua</example>
    public required string Email { get; init; }

    /// <summary>ПІБ.</summary>
    /// <example>Мельник Оксана Петрівна</example>
    public string? FullName { get; init; }

    /// <summary>Код ролі.</summary>
    /// <example>Receptionist</example>
    public required string Role { get; init; }

    /// <summary>Назва ролі.</summary>
    /// <example>Оператор рецепції</example>
    public required string RoleName { get; init; }

    /// <summary>Готель області видимості; null — уся мережа.</summary>
    /// <example>22222222-2222-2222-2222-222222222201</example>
    public Guid? HotelId { get; init; }

    /// <summary>Стан: Active — активний, Blocked — заблокований адміністратором.</summary>
    /// <example>Active</example>
    public UserStatus Status { get; init; }

    /// <summary>Тимчасовий пароль ще не змінено.</summary>
    /// <example>false</example>
    public bool MustChangePassword { get; init; }

    /// <summary>До якого часу вхід тимчасово заблоковано після 5 невдалих спроб, UTC; null — не заблоковано.</summary>
    public DateTime? LockoutEndUtc { get; init; }

    /// <summary>Останній вхід, UTC.</summary>
    public DateTime? LastLoginAtUtc { get; init; }

    /// <summary>Коли створено, UTC.</summary>
    public DateTime CreatedAtUtc { get; init; }

    internal static StaffAccountResponse From(User user) => new()
    {
        Id = user.Id,
        Email = user.Email,
        FullName = user.FullName,
        Role = user.Role.Code,
        RoleName = user.Role.Name,
        HotelId = user.HotelId,
        Status = user.Status,
        MustChangePassword = user.MustChangePassword,
        LockoutEndUtc = user.LockoutEndUtc > DateTime.UtcNow ? user.LockoutEndUtc : null,
        LastLoginAtUtc = user.LastLoginAtUtc,
        CreatedAtUtc = user.CreatedAtUtc,
    };
}

/// <summary>Роль персоналу (таблиця 4.1).</summary>
public sealed class RoleResponse
{
    /// <summary>Код ролі для запитів.</summary>
    /// <example>Receptionist</example>
    public required string Code { get; init; }

    /// <summary>Назва ролі.</summary>
    /// <example>Оператор рецепції</example>
    public required string Name { get; init; }

    /// <summary>Роль працює в одному готелі: обліковому запису потрібен готель (UC-10 А1).</summary>
    /// <example>true</example>
    public bool IsHotelBound { get; init; }

    internal static RoleResponse From(Role role) => new() { Code = role.Code, Name = role.Name, IsHotelBound = role.IsHotelBound };
}

/// <summary>Пошук облікових записів персоналу; кілька умов поєднуються через «і».</summary>
public sealed class StaffAccountListQuery : PageQuery
{
    /// <summary>Код ролі.</summary>
    /// <example>Receptionist</example>
    public string? Role { get; init; }

    /// <summary>Готель області видимості.</summary>
    public Guid? HotelId { get; init; }

    /// <summary>Стан облікового запису.</summary>
    public UserStatus? Status { get; init; }

    /// <summary>Початок електронної пошти або ПІБ, без урахування регістру.</summary>
    /// <example>мельник</example>
    public string? Search { get; init; }

    internal StaffAccountFilter ToFilter() => new(Role, HotelId, Status, Search);
}

/// <summary>Rules of <see cref="CreateStaffAccountRequest"/>.</summary>
public sealed class CreateStaffAccountRequestValidator : RequestValidator<CreateStaffAccountRequest>
{
    /// <summary>Creates the rules; the role and the hotel are checked by the service against the database.</summary>
    public CreateStaffAccountRequestValidator()
    {
        RuleFor(r => r.Email)
            .NotEmpty().WithMessage("Вкажіть електронну пошту.")
            .MaximumLength(256).WithMessage("Електронна пошта має бути не довшою за 256 символів.")
            .EmailAddress().WithMessage("Вкажіть коректну електронну пошту.");
        RuleFor(r => r.FullName).StaffName();
        RuleFor(r => r.Role).NotEmpty().WithMessage("Оберіть роль персоналу.");
    }
}

/// <summary>Rules of <see cref="UpdateStaffAccountRequest"/>.</summary>
public sealed class UpdateStaffAccountRequestValidator : RequestValidator<UpdateStaffAccountRequest>
{
    /// <summary>Creates the rules; the role and the hotel are checked by the service against the database.</summary>
    public UpdateStaffAccountRequestValidator()
    {
        RuleFor(r => r.FullName).StaffName();
        RuleFor(r => r.Role).NotEmpty().WithMessage("Оберіть роль персоналу.");
    }
}

/// <summary>Rules of <see cref="StaffAccountListQuery"/>.</summary>
public sealed class StaffAccountListQueryValidator : RequestValidator<StaffAccountListQuery>
{
    /// <summary>Creates the rules.</summary>
    public StaffAccountListQueryValidator()
    {
        Include(new PageQueryValidator());
        RuleFor(q => q.Role).MaximumLength(32).WithMessage("Код ролі має бути не довшим за 32 символи.");
        RuleFor(q => q.Search).MaximumLength(256).WithMessage("Рядок пошуку має бути не довшим за 256 символів.");
    }
}

/// <summary>The full name of a staff member, as in identity.Users.</summary>
internal static class StaffNameRule
{
    public static IRuleBuilderOptions<T, string> StaffName<T>(this IRuleBuilder<T, string> rule)
        => rule
            .NotEmpty().WithMessage("Вкажіть ПІБ співробітника.")
            .MaximumLength(300).WithMessage("ПІБ має бути не довшим за 300 символів.");
}
