using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Bookings.Contracts;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Domain.Modules.Housekeeping.Events;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Housekeeping;

/// <summary>A fault found in a room (FR-30, UC-16), possibly during a cleaning task (UC-14 A1).</summary>
public record FaultReport(Guid RoomId, string Description, Guid? HousekeepingTaskId);

/// <summary>Filters of the list of faults; null means "any".</summary>
/// <param name="IsOpen">true — only the faults not fixed yet (the list the head housekeeper passes to the engineers).</param>
public record FaultFilter(Guid? HotelId, Guid? RoomId, bool? IsOpen);

/// <summary>A fault with what other modules own: the room and its hotel, the names of the reporter and the resolver.</summary>
/// <param name="Shortage">
/// Only right after the registration: the nights ahead that now have more bookings of the room's category than rooms
/// (UC-16 A2); the managers of the hotel got a letter about them.
/// </param>
public record FaultView(
    MaintenanceIssue Issue, Guid HotelId, string RoomNumber, string? ReportedByName, string? ResolvedByName, IReadOnlyList<ShortageNight>? Shortage = null);

/// <summary>
/// Faults of rooms (FR-30, UC-16). A fault puts a free room or one that needs cleaning out of order in the same
/// transaction, under the rate lock of its pair «hotel – category», because the room leaves the availability (12.8.2);
/// the room is out of order exactly while the fault is open (table 12.18). Fixing the fault returns the room to service
/// as needing cleaning and creates a deep cleaning task (FR-27). A fault in an occupied room is written into the notes
/// of the room instead (UC-16 A1, the endpoint of the room notes). When the room was needed for bookings already made,
/// the managers of the hotel are warned (UC-16 A2).
/// </summary>
public class MaintenanceIssueService(
    ZatyshokDbContext db,
    IHotelScope scope,
    IRoomInventory inventory,
    IRoomCatalog catalog,
    IAvailabilityService availability,
    IUserDirectory staff,
    ICurrentUser currentUser,
    KnownHotels knownHotels,
    TimeProvider time,
    ILogger<MaintenanceIssueService> logger)
{
    /// <summary>How far ahead a fault looks for nights left without a room for every booking (UC-16 A2: «the nearest dates»).</summary>
    public const int ShortageHorizonNights = 30;

    public async Task<PagedList<FaultView>> ListAsync(FaultFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.MaintenanceIssues.AsNoTracking();
        if ((filter.HotelId ?? scope.HotelId) is { } hotelId)
        {
            scope.EnsureIncludes(hotelId);
            var roomIds = (await inventory.GetHotelRoomsAsync(hotelId, cancellationToken)).Select(r => r.Id).ToArray();
            query = query.Where(i => roomIds.Contains(i.RoomId));
        }

        if (filter.RoomId is { } roomId)
        {
            query = query.Where(i => i.RoomId == roomId);
        }

        if (filter.IsOpen is { } isOpen)
        {
            query = isOpen ? query.Where(i => i.ResolvedAtUtc == null) : query.Where(i => i.ResolvedAtUtc != null);
        }

        var issues = await query
            .OrderByDescending(i => i.ResolvedAtUtc == null)
            .ThenByDescending(i => i.ReportedAtUtc)
            .ThenBy(i => i.Id)
            .ToPagedListAsync(page, cancellationToken);

        return new PagedList<FaultView>(await ToViewsAsync(issues.Items, cancellationToken), issues.Page, issues.PageSize, issues.TotalCount);
    }

    public async Task<FaultView> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var issue = await db.MaintenanceIssues.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken) ?? throw NotFound();
        await FindRoomAsync(issue.RoomId, NotFound, cancellationToken);
        return (await ToViewsAsync([issue], cancellationToken)).Single();
    }

    /// <summary>
    /// Registers a fault: Free or Dirty → OutOfOrder (FR-30, UC-16). An occupied room is not put out of order (409 with
    /// the advice to write the fault into its notes, UC-16 A1), nor a room pre-assigned to a booking. If the category
    /// now has more bookings than rooms on some of the next <see cref="ShortageHorizonNights"/> nights, the managers
    /// get a letter in the same transaction and the result lists those nights (UC-16 A2).
    /// </summary>
    public async Task<FaultView> RegisterAsync(FaultReport report, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(report.RoomId, () => new NotFoundException("Номер не знайдено."), cancellationToken);
        if (report.HousekeepingTaskId is { } taskId
            && !await db.HousekeepingTasks.AnyAsync(t => t.Id == taskId && t.RoomId == room.Id, cancellationToken))
        {
            throw new InvalidRequestException(nameof(FaultReport.HousekeepingTaskId), "Завдання на прибирання цього номера не знайдено.");
        }

        // Created before the transaction: a repetition after a failed commit registers the same fault (10.2.2).
        var issue = new MaintenanceIssue(room.Id, report.Description, ReporterId(), Now(), report.HousekeepingTaskId);
        IReadOnlyList<ShortageNight> shortage = [];
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                await inventory.LockRateAsync(room.HotelId, room.RoomCategoryId, ct);
                await inventory.MarkRoomOutOfOrderAsync(room.Id, ct);
                db.MaintenanceIssues.Add(issue);
                await db.SaveChangesAsync(ct);

                // Counted after the save, so the room is no longer among those to sell; the rate lock keeps the
                // bookings of the pair as they are until the commit.
                shortage = await FindShortageAsync(room, ct);
                if (shortage.Count > 0)
                {
                    await WarnOfShortageAsync(issue, room, shortage, ct);
                    await db.SaveChangesAsync(ct);
                }

                return issue;
            },
            ct => db.MaintenanceIssues.AnyAsync(i => i.Id == issue.Id, ct),
            cancellationToken);

        logger.LogInformation("Fault {IssueId} registered: room {RoomId} is out of order.", issue.Id, room.Id);
        if (shortage.Count > 0)
        {
            logger.LogWarning(
                "Fault {IssueId}: the category of room {RoomId} has more bookings than rooms on {Nights} night(s) from {FirstNight}.",
                issue.Id, room.Id, shortage.Count, shortage[0].Night);
        }

        return await GetAsync(issue.Id, cancellationToken) with { Shortage = shortage };
    }

    /// <summary>
    /// The fault is fixed (UC-16): it is closed, the room goes OutOfOrder → Dirty, and a deep cleaning task is created
    /// (FR-27; the type is an assumption of table 12.26). Returning to service adds a room to the availability, so no
    /// rate lock is needed.
    /// </summary>
    public async Task<FaultView> ResolveAsync(Guid id, string? resolutionNote, CancellationToken cancellationToken)
    {
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var issue = await db.MaintenanceIssues.SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw NotFound();
                var room = await FindRoomAsync(issue.RoomId, NotFound, ct);
                var now = Now();

                issue.Resolve(ReporterId(), Text.OrNull(resolutionNote), now);
                await inventory.ReturnRoomToServiceAsync(room.Id, ct);
                db.HousekeepingTasks.Add(new HousekeepingTask(room.Id, HousekeepingTaskType.Deep, now, notes: $"Після усунення несправності: {issue.Description}"));
                await db.SaveChangesAsync(ct);
                return issue;
            },
            ct => db.MaintenanceIssues.AnyAsync(i => i.Id == id && i.ResolvedAtUtc != null, ct),
            cancellationToken);

        logger.LogInformation("Fault {IssueId} resolved: the room returns to service.", id);
        return await GetAsync(id, cancellationToken);
    }

    private async Task<IReadOnlyList<ShortageNight>> FindShortageAsync(RoomInfo room, CancellationToken cancellationToken)
        => (await availability.FindShortagesAsync(room.HotelId, room.RoomCategoryId, ShortageHorizonNights, cancellationToken))
            .Select(n => new ShortageNight(n.Night, n.Rooms, n.Bookings))
            .ToList();

    private async Task WarnOfShortageAsync(MaintenanceIssue issue, RoomInfo room, IReadOnlyList<ShortageNight> shortage, CancellationToken cancellationToken)
    {
        var hotel = await catalog.FindHotelAsync(room.HotelId, cancellationToken)
            ?? throw new InvalidOperationException($"Hotel {room.HotelId} of room {room.Id} not found.");
        var category = (await catalog.GetCategoriesAsync(cancellationToken)).Single(c => c.Id == room.RoomCategoryId);
        issue.WarnOfShortage(hotel.Id, hotel.Name, category.Name, room.Number, shortage, Now());
    }

    // Only signed-in staff reach these endpoints; the table requires the author (12.3.5).
    private Guid ReporterId() => currentUser.UserId ?? throw new InvalidOperationException("A fault needs a signed-in author.");

    private async Task<RoomInfo> FindRoomAsync(Guid roomId, Func<NotFoundException> notFound, CancellationToken cancellationToken)
    {
        var room = await inventory.FindRoomAsync(roomId, cancellationToken);
        if (room is null || !scope.Includes(room.HotelId))
        {
            throw notFound();
        }

        knownHotels.Remember(room.Id, room.HotelId);
        return room;
    }

    private async Task<IReadOnlyList<FaultView>> ToViewsAsync(IReadOnlyList<MaintenanceIssue> issues, CancellationToken cancellationToken)
    {
        if (issues.Count == 0)
        {
            return [];
        }

        var rooms = (await inventory.GetRoomsAsync(issues.Select(i => i.RoomId).ToList(), cancellationToken)).ToDictionary(r => r.Id);
        var people = (await staff.GetStaffAsync(
                issues.Select(i => i.ReportedByUserId).Concat(issues.Select(i => i.ResolvedByUserId).OfType<Guid>()).ToList(),
                cancellationToken))
            .ToDictionary(s => s.Id, s => s.FullName);

        return issues
            .Select(i => new FaultView(
                i,
                rooms[i.RoomId].HotelId,
                rooms[i.RoomId].Number,
                people.GetValueOrDefault(i.ReportedByUserId),
                i.ResolvedByUserId is { } resolver ? people.GetValueOrDefault(resolver) : null))
            .ToList();
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    private static NotFoundException NotFound() => new("Несправність не знайдено.");
}
