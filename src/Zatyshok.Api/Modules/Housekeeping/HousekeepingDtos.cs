using FluentValidation;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Domain.Modules.Housekeeping.Events;
using Zatyshok.Infrastructure.Modules.Housekeeping;

namespace Zatyshok.Api.Modules.Housekeeping;

/// <summary>Завдання на прибирання (FR-27 – FR-29).</summary>
public sealed class HousekeepingTaskResponse
{
    /// <summary>Ідентифікатор завдання.</summary>
    /// <example>ffffffff-ffff-ffff-ffff-ffffffffff01</example>
    public Guid Id { get; init; }

    /// <summary>Готель номера.</summary>
    /// <example>22222222-2222-2222-2222-222222222201</example>
    public Guid HotelId { get; init; }

    /// <summary>Номер, який треба прибрати.</summary>
    /// <example>33333333-3333-3333-3333-333333330002</example>
    public Guid RoomId { get; init; }

    /// <summary>Номер на дверях.</summary>
    /// <example>201</example>
    public required string RoomNumber { get; init; }

    /// <summary>Бронювання, після виїзду за яким створено завдання.</summary>
    public Guid? BookingId { get; init; }

    /// <summary>Тип: AfterDeparture — після виїзду, Routine — поточне, Deep — генеральне.</summary>
    /// <example>Deep</example>
    public HousekeepingTaskType Type { get; init; }

    /// <summary>
    /// Стан: New — нове, Assigned — призначене, InProgress — в роботі, Done — виконано, Cancelled — скасоване.
    /// </summary>
    /// <example>Assigned</example>
    public HousekeepingTaskStatus Status { get; init; }

    /// <summary>Пріоритет: 1 — високий, 2 — звичайний, 3 — низький.</summary>
    /// <example>2</example>
    public short Priority { get; init; }

    /// <summary>Термін виконання, UTC.</summary>
    public DateTime? DueAtUtc { get; init; }

    /// <summary>Покоївка, якій призначено завдання.</summary>
    /// <example>77777777-7777-7777-7777-777777777704</example>
    public Guid? AssignedToUserId { get; init; }

    /// <summary>ПІБ покоївки.</summary>
    /// <example>Бондар Галина Степанівна</example>
    public string? AssigneeName { get; init; }

    /// <summary>Хто створив завдання вручну; null — система.</summary>
    public Guid? CreatedByUserId { get; init; }

    /// <summary>Примітки.</summary>
    public string? Notes { get; init; }

    /// <summary>Коли створено, UTC.</summary>
    public DateTime CreatedAtUtc { get; init; }

    /// <summary>Коли призначено, UTC.</summary>
    public DateTime? AssignedAtUtc { get; init; }

    /// <summary>Коли розпочато, UTC.</summary>
    public DateTime? StartedAtUtc { get; init; }

    /// <summary>Коли виконано, UTC.</summary>
    public DateTime? CompletedAtUtc { get; init; }

    /// <summary>Коли скасовано, UTC.</summary>
    public DateTime? CancelledAtUtc { get; init; }

    internal static HousekeepingTaskResponse From(TaskView view) => new()
    {
        Id = view.Task.Id,
        HotelId = view.HotelId,
        RoomId = view.Task.RoomId,
        RoomNumber = view.RoomNumber,
        BookingId = view.Task.BookingId,
        Type = view.Task.Type,
        Status = view.Task.Status,
        Priority = view.Task.Priority,
        DueAtUtc = view.Task.DueAtUtc,
        AssignedToUserId = view.Task.AssignedToUserId,
        AssigneeName = view.AssigneeName,
        CreatedByUserId = view.Task.CreatedByUserId,
        Notes = view.Task.Notes,
        CreatedAtUtc = view.Task.CreatedAtUtc,
        AssignedAtUtc = view.Task.AssignedAtUtc,
        StartedAtUtc = view.Task.StartedAtUtc,
        CompletedAtUtc = view.Task.CompletedAtUtc,
        CancelledAtUtc = view.Task.CancelledAtUtc,
    };
}

/// <summary>Нове позапланове завдання (UC-15).</summary>
public sealed class NewHousekeepingTaskRequest
{
    /// <summary>Номер.</summary>
    /// <example>33333333-3333-3333-3333-333333330001</example>
    public Guid RoomId { get; init; }

    /// <summary>Тип: Routine — поточне прибирання, Deep — генеральне. Завдання після виїзду створює система.</summary>
    /// <example>Routine</example>
    public HousekeepingTaskType? Type { get; init; }

    /// <summary>Пріоритет: 1 — високий, 2 — звичайний (типово), 3 — низький.</summary>
    /// <example>1</example>
    public short Priority { get; init; } = HousekeepingTask.NormalPriority;

    /// <summary>Термін виконання, UTC.</summary>
    /// <example>2027-03-10T12:00:00Z</example>
    public DateTime? DueAtUtc { get; init; }

    /// <summary>Примітки, до 1000 символів.</summary>
    /// <example>Гість просить прибрати до 12:00.</example>
    public string? Notes { get; init; }

    internal NewTaskData ToData() => new(RoomId, Type!.Value, Priority, DueAtUtc?.ToUniversalTime(), Notes);
}

/// <summary>Кому призначити завдання.</summary>
public sealed class AssignTaskRequest
{
    /// <summary>Покоївка готелю цього номера.</summary>
    /// <example>77777777-7777-7777-7777-777777777704</example>
    public Guid AssignedToUserId { get; init; }
}

/// <summary>Номер, на який чекає рецепція (UC-12 А1).</summary>
public sealed class UrgentCleaningRequest
{
    /// <summary>Номер, що потребує прибирання.</summary>
    /// <example>33333333-3333-3333-3333-333333330002</example>
    public Guid RoomId { get; init; }
}

/// <summary>Фільтри списку завдань. Покоївка завжди бачить лише свої завдання.</summary>
public sealed class HousekeepingTaskListQuery : PageQuery
{
    /// <summary>Готель; користувач готелю бачить лише свій (інший дає 403).</summary>
    public Guid? HotelId { get; init; }

    /// <summary>Номер.</summary>
    public Guid? RoomId { get; init; }

    /// <summary>Стан: New, Assigned, InProgress, Done або Cancelled.</summary>
    public HousekeepingTaskStatus? Status { get; init; }

    /// <summary>Покоївка.</summary>
    public Guid? AssignedToUserId { get; init; }

    internal TaskFilter ToFilter() => new(HotelId, RoomId, Status, AssignedToUserId);
}

/// <summary>Покоївка готелю, якій можна призначити завдання.</summary>
public sealed class HousekeeperResponse
{
    /// <summary>Ідентифікатор користувача.</summary>
    /// <example>77777777-7777-7777-7777-777777777704</example>
    public Guid Id { get; init; }

    /// <summary>ПІБ.</summary>
    /// <example>Бондар Галина Степанівна</example>
    public required string FullName { get; init; }

    internal static HousekeeperResponse From(Housekeeper housekeeper) => new() { Id = housekeeper.Id, FullName = housekeeper.FullName };
}

/// <summary>Несправність номера (FR-30).</summary>
public sealed class MaintenanceIssueResponse
{
    /// <summary>Ідентифікатор несправності.</summary>
    /// <example>eeeeeeee-eeee-eeee-eeee-eeeeeeeeee01</example>
    public Guid Id { get; init; }

    /// <summary>Готель номера.</summary>
    /// <example>22222222-2222-2222-2222-222222222201</example>
    public Guid HotelId { get; init; }

    /// <summary>Номер.</summary>
    /// <example>33333333-3333-3333-3333-333333330002</example>
    public Guid RoomId { get; init; }

    /// <summary>Номер на дверях.</summary>
    /// <example>201</example>
    public required string RoomNumber { get; init; }

    /// <summary>Завдання на прибирання, під час якого виявлено несправність (UC-14 А1).</summary>
    public Guid? HousekeepingTaskId { get; init; }

    /// <summary>Опис проблеми.</summary>
    /// <example>Не охолоджує кондиціонер.</example>
    public required string Description { get; init; }

    /// <summary>Хто виявив.</summary>
    public Guid ReportedByUserId { get; init; }

    /// <summary>ПІБ того, хто виявив.</summary>
    public string? ReportedByName { get; init; }

    /// <summary>Коли виявлено, UTC.</summary>
    public DateTime ReportedAtUtc { get; init; }

    /// <summary>Чи не усунено ще несправність: доки вона відкрита, номер «на ремонті».</summary>
    /// <example>true</example>
    public bool IsOpen { get; init; }

    /// <summary>Хто повернув номер в експлуатацію.</summary>
    public Guid? ResolvedByUserId { get; init; }

    /// <summary>ПІБ того, хто повернув номер в експлуатацію.</summary>
    public string? ResolvedByName { get; init; }

    /// <summary>Коли усунено, UTC.</summary>
    public DateTime? ResolvedAtUtc { get; init; }

    /// <summary>Що зроблено.</summary>
    public string? ResolutionNote { get; init; }

    /// <summary>
    /// Лише у відповіді на реєстрацію: ночі найближчих 30 днів, на які підтверджених бронювань категорії номера тепер
    /// більше, ніж номерів, які можна продати (UC-16 А2); менеджерам готелю надіслано лист. Порожній, якщо нестачі
    /// немає, і в усіх інших відповідях.
    /// </summary>
    public IReadOnlyList<ShortageNightResponse> Shortage { get; init; } = [];

    internal static MaintenanceIssueResponse From(FaultView view) => new()
    {
        Id = view.Issue.Id,
        HotelId = view.HotelId,
        RoomId = view.Issue.RoomId,
        RoomNumber = view.RoomNumber,
        HousekeepingTaskId = view.Issue.HousekeepingTaskId,
        Description = view.Issue.Description,
        ReportedByUserId = view.Issue.ReportedByUserId,
        ReportedByName = view.ReportedByName,
        ReportedAtUtc = view.Issue.ReportedAtUtc,
        IsOpen = view.Issue.IsOpen,
        ResolvedByUserId = view.Issue.ResolvedByUserId,
        ResolvedByName = view.ResolvedByName,
        ResolvedAtUtc = view.Issue.ResolvedAtUtc,
        ResolutionNote = view.Issue.ResolutionNote,
        Shortage = (view.Shortage ?? []).Select(ShortageNightResponse.From).ToList(),
    };
}

/// <summary>Ніч, на яку бронювань категорії більше, ніж номерів (UC-16 А2).</summary>
public sealed class ShortageNightResponse
{
    /// <summary>Ніч: дата її початку за календарем готелю.</summary>
    /// <example>2026-12-12</example>
    public DateOnly Night { get; init; }

    /// <summary>Номерів категорії, які можна продати: діючі й не на ремонті.</summary>
    /// <example>4</example>
    public int Rooms { get; init; }

    /// <summary>Підтверджених бронювань і проживань категорії на цю ніч.</summary>
    /// <example>5</example>
    public int Bookings { get; init; }

    internal static ShortageNightResponse From(ShortageNight night) => new() { Night = night.Night, Rooms = night.Rooms, Bookings = night.Bookings };
}

/// <summary>Нова несправність (UC-16).</summary>
public sealed class NewMaintenanceIssueRequest
{
    /// <summary>Номер у стані «вільний» або «потребує прибирання».</summary>
    /// <example>33333333-3333-3333-3333-333333330001</example>
    public Guid RoomId { get; init; }

    /// <summary>Опис проблеми, до 2000 символів.</summary>
    /// <example>Не працює кондиціонер.</example>
    public string Description { get; init; } = string.Empty;

    /// <summary>Завдання на прибирання цього номера, під час якого виявлено несправність (UC-14 А1).</summary>
    public Guid? HousekeepingTaskId { get; init; }

    internal FaultReport ToReport() => new(RoomId, Description, HousekeepingTaskId);
}

/// <summary>Повернення номера в експлуатацію.</summary>
public sealed class ResolveMaintenanceIssueRequest
{
    /// <summary>Що зроблено, до 2000 символів.</summary>
    /// <example>Замінено картридж змішувача.</example>
    public string? ResolutionNote { get; init; }
}

/// <summary>Фільтри списку несправностей.</summary>
public sealed class MaintenanceIssueListQuery : PageQuery
{
    /// <summary>Готель; користувач готелю бачить лише свій (інший дає 403).</summary>
    public Guid? HotelId { get; init; }

    /// <summary>Номер.</summary>
    public Guid? RoomId { get; init; }

    /// <summary>true — лише не усунені (перелік для інженерно-технічної служби), false — лише усунені.</summary>
    public bool? IsOpen { get; init; }

    internal FaultFilter ToFilter() => new(HotelId, RoomId, IsOpen);
}

/// <summary>Rules of <see cref="NewHousekeepingTaskRequest"/>.</summary>
public sealed class NewHousekeepingTaskRequestValidator : RequestValidator<NewHousekeepingTaskRequest>
{
    /// <summary>Creates the rules.</summary>
    public NewHousekeepingTaskRequestValidator()
    {
        RuleFor(t => t.RoomId)
            .NotEmpty().WithMessage("Вкажіть номер.");
        RuleFor(t => t.Type)
            .NotNull().WithMessage("Вкажіть тип прибирання.")
            .Must(type => type is HousekeepingTaskType.Routine or HousekeepingTaskType.Deep)
            .WithMessage("Вручну створюються поточні (Routine) і генеральні (Deep) прибирання; завдання після виїзду створює система.");
        RuleFor(t => t.Priority)
            .InclusiveBetween(HousekeepingTask.HighPriority, HousekeepingTask.LowPriority)
            .WithMessage("Пріоритет — від 1 (високий) до 3 (низький).");
        RuleFor(t => t.Notes)
            .MaximumLength(1000).WithMessage("Примітки мають бути не довшими за 1000 символів.");
    }
}

/// <summary>Rules of <see cref="AssignTaskRequest"/>.</summary>
public sealed class AssignTaskRequestValidator : RequestValidator<AssignTaskRequest>
{
    /// <summary>Creates the rules.</summary>
    public AssignTaskRequestValidator()
    {
        RuleFor(a => a.AssignedToUserId)
            .NotEmpty().WithMessage("Оберіть покоївку.");
    }
}

/// <summary>Rules of <see cref="UrgentCleaningRequest"/>.</summary>
public sealed class UrgentCleaningRequestValidator : RequestValidator<UrgentCleaningRequest>
{
    /// <summary>Creates the rules.</summary>
    public UrgentCleaningRequestValidator()
    {
        RuleFor(r => r.RoomId)
            .NotEmpty().WithMessage("Оберіть номер.");
    }
}

/// <summary>Rules of <see cref="HousekeepingTaskListQuery"/>.</summary>
public sealed class HousekeepingTaskListQueryValidator : RequestValidator<HousekeepingTaskListQuery>
{
    /// <summary>Creates the rules.</summary>
    public HousekeepingTaskListQueryValidator()
    {
        Include(new PageQueryValidator());
    }
}

/// <summary>Rules of <see cref="NewMaintenanceIssueRequest"/>.</summary>
public sealed class NewMaintenanceIssueRequestValidator : RequestValidator<NewMaintenanceIssueRequest>
{
    /// <summary>Creates the rules.</summary>
    public NewMaintenanceIssueRequestValidator()
    {
        RuleFor(i => i.RoomId)
            .NotEmpty().WithMessage("Вкажіть номер.");
        RuleFor(i => i.Description)
            .NotEmpty().WithMessage("Опишіть несправність.")
            .MaximumLength(2000).WithMessage("Опис несправності має бути не довшим за 2000 символів.");
    }
}

/// <summary>Rules of <see cref="ResolveMaintenanceIssueRequest"/>.</summary>
public sealed class ResolveMaintenanceIssueRequestValidator : RequestValidator<ResolveMaintenanceIssueRequest>
{
    /// <summary>Creates the rules.</summary>
    public ResolveMaintenanceIssueRequestValidator()
    {
        RuleFor(r => r.ResolutionNote)
            .MaximumLength(2000).WithMessage("Опис усунення має бути не довшим за 2000 символів.");
    }
}

/// <summary>Rules of <see cref="MaintenanceIssueListQuery"/>.</summary>
public sealed class MaintenanceIssueListQueryValidator : RequestValidator<MaintenanceIssueListQuery>
{
    /// <summary>Creates the rules.</summary>
    public MaintenanceIssueListQueryValidator()
    {
        Include(new PageQueryValidator());
    }
}
