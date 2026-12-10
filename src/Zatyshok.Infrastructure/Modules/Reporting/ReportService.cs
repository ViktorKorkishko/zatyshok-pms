using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Reporting;

/// <summary>How the days of a report are grouped (FR-35).</summary>
public enum ReportGrouping
{
    Day,
    Month,
}

/// <summary>A report request: the nights from <paramref name="From"/> to <paramref name="To"/>, both included.</summary>
/// <param name="HotelId">One hotel, or null for the whole network (only for a user of the whole network).</param>
public sealed record ReportRequest(DateOnly From, DateOnly To, Guid? HotelId, ReportGrouping GroupBy);

/// <summary>
/// The figures of FR-35 and FR-36 for some hotels and nights. The available room-nights are the active rooms of a
/// hotel, those out of order included, times the days (FR-35, assumption); the room count is the current one.
/// </summary>
public sealed record ReportFigures(long AvailableRoomNights, long OccupiedRoomNights, decimal RoomRevenue, decimal ServiceRevenue)
{
    public static readonly ReportFigures Zero = new(0, 0, 0m, 0m);

    /// <summary>Occupied ÷ available room-nights, in per cent; null without available room-nights.</summary>
    public decimal? OccupancyPct => AvailableRoomNights == 0 ? null : Round(100m * OccupiedRoomNights / AvailableRoomNights);

    public decimal TotalRevenue => RoomRevenue + ServiceRevenue;

    /// <summary>ADR: room revenue ÷ occupied room-nights (FR-36); null when no room was occupied.</summary>
    public decimal? AverageDailyRate => OccupiedRoomNights == 0 ? null : Round(RoomRevenue / OccupiedRoomNights);

    /// <summary>RevPAR: room revenue ÷ available room-nights (FR-36).</summary>
    public decimal? RevenuePerAvailableRoom => AvailableRoomNights == 0 ? null : Round(RoomRevenue / AvailableRoomNights);

    public static ReportFigures operator +(ReportFigures a, ReportFigures b) => new(
        a.AvailableRoomNights + b.AvailableRoomNights,
        a.OccupiedRoomNights + b.OccupiedRoomNights,
        a.RoomRevenue + b.RoomRevenue,
        a.ServiceRevenue + b.ServiceRevenue);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <summary>A day or a month of the report; a month at the edge of the period covers only its days in it.</summary>
public sealed record ReportPeriod(DateOnly Start, DateOnly End, ReportFigures Figures);

/// <summary>The figures of one hotel for the whole period, for the comparison of hotels (FR-36).</summary>
public sealed record HotelReportLine(Guid HotelId, string HotelName, ReportFigures Figures);

public sealed record Report(
    ReportRequest Request,
    IReadOnlyList<ReportPeriod> Periods,
    IReadOnlyList<HotelReportLine> Hotels,
    ReportFigures Total);

/// <summary>
/// The occupancy and revenue reports (FR-35, FR-36, UC-24) of the module «Звітність» (table 9.6). It has no tables:
/// it reads the views of the "reporting" schema (12.8.3), which collect the stays and the invoices of the other
/// modules. A user of one hotel gets the reports of that hotel only (FR-02).
/// </summary>
public sealed class ReportService(ZatyshokDbContext db, IHotelScope scope)
{
    /// <summary>The longest period of a report: a year by days or by months.</summary>
    public const int MaxDays = 366;

    /// <exception cref="HotelScopeException">The hotel, or the whole network, is outside the user's scope.</exception>
    /// <exception cref="NotFoundException">There is no such hotel.</exception>
    public async Task<Report> BuildAsync(ReportRequest request, CancellationToken cancellationToken)
    {
        // A user of one hotel who names none gets the report of the own hotel.
        var hotelId = request.HotelId ?? scope.HotelId;
        if (hotelId is { } id)
        {
            scope.EnsureIncludes(id);
        }

        var inventory = await db.Database
            .SqlQuery<InventoryRow>($"""
                SELECT hotel_id AS "HotelId", hotel_name AS "HotelName", is_active AS "IsActive", rooms_in_inventory AS "Rooms"
                FROM reporting.v_hotel_inventory
                """)
            .ToListAsync(cancellationToken);
        if (hotelId is not null && inventory.All(h => h.HotelId != hotelId))
        {
            throw new NotFoundException("Готель не знайдено.");
        }

        var candidates = inventory.Where(h => hotelId is null || h.HotelId == hotelId).ToList();
        var candidateIds = candidates.Select(h => h.HotelId).ToArray();
        var days = await db.Database
            .SqlQuery<DayRow>($"""
                SELECT hotel_id AS "HotelId", night AS "Night", rooms_occupied AS "Occupied",
                       room_revenue AS "RoomRevenue", service_revenue AS "ServiceRevenue"
                FROM reporting.v_hotel_occupancy_daily
                WHERE night BETWEEN {request.From} AND {request.To} AND hotel_id = ANY({candidateIds})
                """)
            .ToListAsync(cancellationToken);

        // The network: the hotels that work now, and a closed one for the period when it still had stays.
        var withStays = days.Select(d => d.HotelId).ToHashSet();
        var hotels = candidates
            .Where(h => hotelId is not null || h.IsActive || withStays.Contains(h.HotelId))
            .OrderBy(h => h.HotelName, StringComparer.CurrentCulture)
            .ToList();

        var byHotelAndNight = days.ToDictionary(d => (d.HotelId, d.Night));
        var periods = Periods(request).Select(p => new ReportPeriod(p.Start, p.End, Sum(hotels, p.Start, p.End, byHotelAndNight))).ToList();
        var lines = hotels
            .Select(h => new HotelReportLine(h.HotelId, h.HotelName, Sum([h], request.From, request.To, byHotelAndNight)))
            .ToList();
        var total = lines.Aggregate(ReportFigures.Zero, (sum, line) => sum + line.Figures);
        return new Report(request with { HotelId = hotelId }, periods, lines, total);
    }

    private static ReportFigures Sum(
        IReadOnlyList<InventoryRow> hotels, DateOnly start, DateOnly end, Dictionary<(Guid, DateOnly), DayRow> days)
    {
        var count = end.DayNumber - start.DayNumber + 1;
        var figures = ReportFigures.Zero;
        foreach (var hotel in hotels)
        {
            figures += new ReportFigures(hotel.Rooms * count, 0, 0m, 0m);
            for (var night = start; night <= end; night = night.AddDays(1))
            {
                if (days.TryGetValue((hotel.HotelId, night), out var day))
                {
                    figures += new ReportFigures(0, day.Occupied, day.RoomRevenue, day.ServiceRevenue);
                }
            }
        }

        return figures;
    }

    private static IEnumerable<(DateOnly Start, DateOnly End)> Periods(ReportRequest request)
    {
        for (var start = request.From; start <= request.To;)
        {
            var end = request.GroupBy == ReportGrouping.Day
                ? start
                : new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1);
            if (end > request.To)
            {
                end = request.To;
            }

            yield return (start, end);
            start = end.AddDays(1);
        }
    }

    private sealed record InventoryRow(Guid HotelId, string HotelName, bool IsActive, long Rooms);

    private sealed record DayRow(Guid HotelId, DateOnly Night, long Occupied, decimal RoomRevenue, decimal ServiceRevenue);
}
