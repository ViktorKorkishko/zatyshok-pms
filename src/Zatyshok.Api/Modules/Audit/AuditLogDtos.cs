using System.Text.Json;
using FluentValidation;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Audit;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Infrastructure.Modules.Audit;

namespace Zatyshok.Api.Modules.Audit;

/// <summary>Запис журналу аудиту (FR-04).</summary>
public sealed class AuditLogResponse
{
    /// <summary>Ідентифікатор запису.</summary>
    public Guid Id { get; init; }

    /// <summary>Коли відбулася дія, UTC.</summary>
    public DateTime OccurredAtUtc { get; init; }

    /// <summary>Хто виконав дію; null — система або анонімна спроба входу.</summary>
    /// <example>77777777-7777-7777-7777-777777777706</example>
    public Guid? UserId { get; init; }

    /// <summary>ПІБ співробітника на момент дії; для гостя і системи — null.</summary>
    /// <example>Ткаченко Дмитро Олегович</example>
    public string? UserName { get; init; }

    /// <summary>Готель, якого стосується дія; null — уся мережа.</summary>
    /// <example>22222222-2222-2222-2222-222222222201</example>
    public Guid? HotelId { get; init; }

    /// <summary>
    /// Дія: Create — створення, Update — зміна, StatusChange — зміна стану, Delete — видалення, Login — вхід,
    /// LoginFailed — невдалий вхід, Lockout — тимчасове блокування, PasswordChange — зміна пароля.
    /// </summary>
    /// <example>StatusChange</example>
    public AuditAction Action { get; init; }

    /// <summary>Тип сутності: Booking, Room, User, HousekeepingTask, Invoice, InvoiceItem або Payment.</summary>
    /// <example>Room</example>
    public required string EntityType { get; init; }

    /// <summary>Ідентифікатор сутності.</summary>
    public Guid? EntityId { get; init; }

    /// <summary>
    /// Змінені поля: <c>{"Поле": [старе, нове]}</c>. Значення персональних даних замінено на «***» (NFR-09), хеш
    /// пароля не записується ніколи.
    /// </summary>
    public JsonElement? Changes { get; init; }

    /// <summary>Ідентифікатор HTTP-запиту: однаковий у записів однієї операції.</summary>
    public string? CorrelationId { get; init; }

    internal static AuditLogResponse From(AuditLog entry) => new()
    {
        Id = entry.Id,
        OccurredAtUtc = entry.OccurredAtUtc,
        UserId = entry.UserId,
        UserName = entry.UserName,
        HotelId = entry.HotelId,
        Action = entry.Action,
        EntityType = entry.EntityType,
        EntityId = entry.EntityId,
        Changes = entry.Changes is null ? null : JsonDocument.Parse(entry.Changes).RootElement.Clone(),
        CorrelationId = entry.CorrelationId,
    };
}

/// <summary>Фільтри журналу аудиту (UC-19); кілька умов поєднуються через «і». Записи — від новіших до старіших.</summary>
public sealed class AuditLogListQuery : PageQuery
{
    /// <summary>Початок періоду, UTC, включно (ISO 8601, наприклад 2026-12-01T00:00:00Z).</summary>
    public DateTime? From { get; init; }

    /// <summary>Кінець періоду, UTC, не включно.</summary>
    public DateTime? To { get; init; }

    /// <summary>Хто виконав дію.</summary>
    public Guid? UserId { get; init; }

    /// <summary>Тип сутності: Booking, Room, User, HousekeepingTask, Invoice, InvoiceItem або Payment.</summary>
    /// <example>Room</example>
    public string? EntityType { get; init; }

    /// <summary>Ідентифікатор сутності, наприклад номера.</summary>
    public Guid? EntityId { get; init; }

    /// <summary>Дія.</summary>
    public AuditAction? Action { get; init; }

    /// <summary>Готель; менеджер готелю бачить лише свій готель (інший дає 403).</summary>
    public Guid? HotelId { get; init; }

    internal AuditLogFilter ToFilter() => new(Utc(From), Utc(To), UserId, EntityType, EntityId, Action, HotelId);

    // A value with «Z» or an offset comes as local time; one without them is taken as UTC.
    private static DateTime? Utc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
        { } other => DateTime.SpecifyKind(other, DateTimeKind.Utc),
    };
}

/// <summary>Rules of <see cref="AuditLogListQuery"/>.</summary>
public sealed class AuditLogListQueryValidator : RequestValidator<AuditLogListQuery>
{
    /// <summary>Creates the rules.</summary>
    public AuditLogListQueryValidator()
    {
        Include(new PageQueryValidator());
        RuleFor(q => q.To)
            .GreaterThan(q => q.From).When(q => q.From is not null && q.To is not null)
            .WithMessage("Кінець періоду має бути пізніше за початок.");
        RuleFor(q => q.EntityType).MaximumLength(100).WithMessage("Тип сутності має бути не довшим за 100 символів.");
    }
}
