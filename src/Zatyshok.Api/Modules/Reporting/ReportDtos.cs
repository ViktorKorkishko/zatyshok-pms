using FluentValidation;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Infrastructure.Modules.Reporting;

namespace Zatyshok.Api.Modules.Reporting;

/// <summary>Період, готель і розбивка звіту (UC-24).</summary>
public sealed class ReportQuery
{
    /// <summary>Перша ніч періоду.</summary>
    /// <example>2027-03-01</example>
    public DateOnly? From { get; init; }

    /// <summary>Остання ніч періоду, включно; період — не довше 366 днів.</summary>
    /// <example>2027-03-31</example>
    public DateOnly? To { get; init; }

    /// <summary>
    /// Готель; без нього — уся мережа, яку бачить лише користувач мережі. Користувач готелю без параметра отримує
    /// звіт свого готелю, а чужий готель дає 403.
    /// </summary>
    /// <example>22222222-2222-2222-2222-222222222202</example>
    public Guid? HotelId { get; init; }

    /// <summary>Розбивка: Day — по днях (типово), Month — по місяцях.</summary>
    /// <example>Day</example>
    public ReportGrouping GroupBy { get; init; } = ReportGrouping.Day;

    internal ReportRequest ToRequest() => new(From!.Value, To!.Value, HotelId, GroupBy);
}

/// <summary>Rules of <see cref="ReportQuery"/>.</summary>
public sealed class ReportQueryValidator : RequestValidator<ReportQuery>
{
    /// <summary>Creates the rules.</summary>
    public ReportQueryValidator()
    {
        RuleFor(q => q.From).NotNull().WithMessage("Вкажіть початок періоду.");
        RuleFor(q => q.To)
            .NotNull().WithMessage("Вкажіть кінець періоду.")
            .Must((q, to) => q.From is null || to is null || to >= q.From)
            .WithMessage("Кінець періоду не може бути раніше за початок.")
            .Must((q, to) => q.From is null || to is null || to.Value.DayNumber - q.From.Value.DayNumber < ReportService.MaxDays)
            .WithMessage($"Період звіту — не довше {ReportService.MaxDays} днів.");
        RuleFor(q => q.GroupBy).IsInEnum().WithMessage("Розбивка — Day або Month.");
    }
}

/// <summary>Звіт про завантаження (FR-35).</summary>
public sealed class OccupancyReportResponse
{
    /// <summary>Перша ніч періоду.</summary>
    public DateOnly From { get; init; }

    /// <summary>Остання ніч періоду, включно.</summary>
    public DateOnly To { get; init; }

    /// <summary>Готель звіту; null — уся мережа.</summary>
    public Guid? HotelId { get; init; }

    /// <summary>Розбивка: Day або Month.</summary>
    public ReportGrouping GroupBy { get; init; }

    /// <summary>Дні або місяці періоду; крайній місяць охоплює лише свої дні в періоді.</summary>
    public required IReadOnlyList<OccupancyPeriodResponse> Periods { get; init; }

    /// <summary>Готелі звіту за весь період, за назвою.</summary>
    public required IReadOnlyList<HotelOccupancyResponse> Hotels { get; init; }

    /// <summary>Разом за період.</summary>
    public required OccupancyFiguresResponse Total { get; init; }

    internal static OccupancyReportResponse Create(Report report) => new()
    {
        From = report.Request.From,
        To = report.Request.To,
        HotelId = report.Request.HotelId,
        GroupBy = report.Request.GroupBy,
        Periods = report.Periods.Select(p => new OccupancyPeriodResponse { Start = p.Start, End = p.End, Figures = OccupancyFiguresResponse.From(p.Figures) }).ToList(),
        Hotels = report.Hotels.Select(h => new HotelOccupancyResponse { HotelId = h.HotelId, HotelName = h.HotelName, Figures = OccupancyFiguresResponse.From(h.Figures) }).ToList(),
        Total = OccupancyFiguresResponse.From(report.Total),
    };
}

/// <summary>День або місяць звіту про завантаження.</summary>
public sealed class OccupancyPeriodResponse
{
    /// <summary>Перший день.</summary>
    /// <example>2027-03-01</example>
    public DateOnly Start { get; init; }

    /// <summary>Останній день, включно; для розбивки по днях — той самий.</summary>
    /// <example>2027-03-01</example>
    public DateOnly End { get; init; }

    /// <summary>Показники.</summary>
    public required OccupancyFiguresResponse Figures { get; init; }
}

/// <summary>Готель у звіті про завантаження.</summary>
public sealed class HotelOccupancyResponse
{
    /// <summary>Готель.</summary>
    /// <example>22222222-2222-2222-2222-222222222202</example>
    public Guid HotelId { get; init; }

    /// <summary>Назва готелю.</summary>
    /// <example>Затишок Львів</example>
    public required string HotelName { get; init; }

    /// <summary>Показники за весь період.</summary>
    public required OccupancyFiguresResponse Figures { get; init; }
}

/// <summary>Показники завантаження (FR-35).</summary>
public sealed class OccupancyFiguresResponse
{
    /// <summary>
    /// Доступні номеро-ночі: діючі номери готелю, включно з тими, що на ремонті, помножені на кількість днів.
    /// </summary>
    /// <example>620</example>
    public long AvailableRoomNights { get; init; }

    /// <summary>Зайняті номеро-ночі: ночі проживання заселених і вже виселених гостей.</summary>
    /// <example>403</example>
    public long OccupiedRoomNights { get; init; }

    /// <summary>Завантаження, %: зайняті ÷ доступні номеро-ночі; null, якщо доступних немає.</summary>
    /// <example>65.00</example>
    public decimal? OccupancyPct { get; init; }

    internal static OccupancyFiguresResponse From(ReportFigures figures) => new()
    {
        AvailableRoomNights = figures.AvailableRoomNights,
        OccupiedRoomNights = figures.OccupiedRoomNights,
        OccupancyPct = figures.OccupancyPct,
    };
}

/// <summary>Звіт про доходи (FR-36).</summary>
public sealed class RevenueReportResponse
{
    /// <summary>Перша ніч періоду.</summary>
    public DateOnly From { get; init; }

    /// <summary>Остання ніч періоду, включно.</summary>
    public DateOnly To { get; init; }

    /// <summary>Готель звіту; null — уся мережа.</summary>
    public Guid? HotelId { get; init; }

    /// <summary>Розбивка: Day або Month.</summary>
    public ReportGrouping GroupBy { get; init; }

    /// <summary>Дні або місяці періоду; крайній місяць охоплює лише свої дні в періоді.</summary>
    public required IReadOnlyList<RevenuePeriodResponse> Periods { get; init; }

    /// <summary>Порівняння готелів за весь період, за назвою.</summary>
    public required IReadOnlyList<HotelRevenueResponse> Hotels { get; init; }

    /// <summary>Разом за період.</summary>
    public required RevenueFiguresResponse Total { get; init; }

    internal static RevenueReportResponse Create(Report report) => new()
    {
        From = report.Request.From,
        To = report.Request.To,
        HotelId = report.Request.HotelId,
        GroupBy = report.Request.GroupBy,
        Periods = report.Periods.Select(p => new RevenuePeriodResponse { Start = p.Start, End = p.End, Figures = RevenueFiguresResponse.From(p.Figures) }).ToList(),
        Hotels = report.Hotels.Select(h => new HotelRevenueResponse { HotelId = h.HotelId, HotelName = h.HotelName, Figures = RevenueFiguresResponse.From(h.Figures) }).ToList(),
        Total = RevenueFiguresResponse.From(report.Total),
    };
}

/// <summary>День або місяць звіту про доходи.</summary>
public sealed class RevenuePeriodResponse
{
    /// <summary>Перший день.</summary>
    /// <example>2027-03-01</example>
    public DateOnly Start { get; init; }

    /// <summary>Останній день, включно; для розбивки по днях — той самий.</summary>
    /// <example>2027-03-31</example>
    public DateOnly End { get; init; }

    /// <summary>Показники.</summary>
    public required RevenueFiguresResponse Figures { get; init; }
}

/// <summary>Готель у порівнянні за доходами (FR-36).</summary>
public sealed class HotelRevenueResponse
{
    /// <summary>Готель.</summary>
    /// <example>22222222-2222-2222-2222-222222222202</example>
    public Guid HotelId { get; init; }

    /// <summary>Назва готелю.</summary>
    /// <example>Затишок Львів</example>
    public required string HotelName { get; init; }

    /// <summary>Показники за весь період.</summary>
    public required RevenueFiguresResponse Figures { get; init; }
}

/// <summary>
/// Показники доходів (FR-36). Дохід — позиції рахунків (не анульованих) за проживання гостей, які заселилися: ночі
/// проживання і послуги, за датою надання; передоплата скасованого бронювання доходом не є.
/// </summary>
public sealed class RevenueFiguresResponse
{
    /// <summary>Дохід від проживання, грн.</summary>
    /// <example>967200.00</example>
    public decimal RoomRevenue { get; init; }

    /// <summary>Дохід від послуг, грн.</summary>
    /// <example>84350.00</example>
    public decimal ServiceRevenue { get; init; }

    /// <summary>Дохід разом, грн.</summary>
    /// <example>1051550.00</example>
    public decimal TotalRevenue { get; init; }

    /// <summary>Доступні номеро-ночі, як у звіті про завантаження.</summary>
    /// <example>620</example>
    public long AvailableRoomNights { get; init; }

    /// <summary>Зайняті номеро-ночі.</summary>
    /// <example>403</example>
    public long OccupiedRoomNights { get; init; }

    /// <summary>ADR — середній тариф: дохід від проживання ÷ зайняті номеро-ночі, грн; null без зайнятих.</summary>
    /// <example>2400.00</example>
    public decimal? AverageDailyRate { get; init; }

    /// <summary>RevPAR — дохід на доступний номер: дохід від проживання ÷ доступні номеро-ночі, грн.</summary>
    /// <example>1560.00</example>
    public decimal? RevPar { get; init; }

    internal static RevenueFiguresResponse From(ReportFigures figures) => new()
    {
        RoomRevenue = figures.RoomRevenue,
        ServiceRevenue = figures.ServiceRevenue,
        TotalRevenue = figures.TotalRevenue,
        AvailableRoomNights = figures.AvailableRoomNights,
        OccupiedRoomNights = figures.OccupiedRoomNights,
        AverageDailyRate = figures.AverageDailyRate,
        RevPar = figures.RevenuePerAvailableRoom,
    };
}
