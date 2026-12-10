using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Rooms.Contracts;
using Zatyshok.Infrastructure.Common;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Housekeeping;

/// <summary>A cleaning task that a head housekeeper plans by hand (UC-15): a routine or a deep cleaning.</summary>
/// <param name="Priority">1 — high, 2 — normal, 3 — low.</param>
public record NewTaskData(Guid RoomId, HousekeepingTaskType Type, short Priority, DateTime? DueAtUtc, string? Notes);

/// <summary>Filters of the task list (FR-28); null means "any".</summary>
public record TaskFilter(Guid? HotelId, Guid? RoomId, HousekeepingTaskStatus? Status, Guid? AssignedToUserId);

/// <summary>A task with what other modules own: the room and its hotel, the name of the assignee.</summary>
public record TaskView(HousekeepingTask Task, Guid HotelId, string RoomNumber, string? AssigneeName);

/// <summary>A housekeeper of a hotel with an active account: someone a task can be assigned to (UC-15).</summary>
public record Housekeeper(Guid Id, string FullName);

/// <summary>
/// Cleaning tasks (FR-27 – FR-29, UC-14, UC-15, UC-23). The system creates them after a check-out and after a room
/// returns to service; a head housekeeper or a hotel manager plans routine and deep cleanings, assigns the tasks to the
/// housekeepers of the hotel and cancels the needless ones. A housekeeper sees only the own tasks, starts and finishes
/// them; a finished task makes a room that needs cleaning free (FR-29).
/// <para>
/// A task keeps only its room (3NF): the hotel scope (FR-02) is that of the room, read through the room inventory of
/// «Номерний фонд і тарифи» (9.4.1, rule 1).
/// </para>
/// </summary>
public class HousekeepingTaskService(
    ZatyshokDbContext db,
    IHotelScope scope,
    IRoomInventory inventory,
    IUserDirectory staff,
    ICurrentUser currentUser,
    KnownHotels knownHotels,
    TimeProvider time,
    ILogger<HousekeepingTaskService> logger)
{
    /// <summary>
    /// The tasks of the user's hotel, or of the chosen hotel for a user of the whole network. A housekeeper gets only
    /// the tasks assigned to her (UC-23). Open tasks come first, by priority and due time; done and cancelled ones last.
    /// </summary>
    public async Task<PagedList<TaskView>> ListAsync(TaskFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.HousekeepingTasks.AsNoTracking();
        if (OnlyOwnTasks)
        {
            query = query.Where(t => t.AssignedToUserId == currentUser.UserId);
        }

        if ((filter.HotelId ?? scope.HotelId) is { } hotelId)
        {
            scope.EnsureIncludes(hotelId);
            var roomIds = (await inventory.GetHotelRoomsAsync(hotelId, cancellationToken)).Select(r => r.Id).ToArray();
            query = query.Where(t => roomIds.Contains(t.RoomId));
        }

        if (filter.RoomId is { } roomId)
        {
            query = query.Where(t => t.RoomId == roomId);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(t => t.Status == status);
        }

        if (filter.AssignedToUserId is { } assigneeId)
        {
            query = query.Where(t => t.AssignedToUserId == assigneeId);
        }

        var tasks = await query
            .OrderBy(t => t.Status == HousekeepingTaskStatus.Done || t.Status == HousekeepingTaskStatus.Cancelled)
            .ThenBy(t => t.Priority)
            .ThenBy(t => t.DueAtUtc == null)
            .ThenBy(t => t.DueAtUtc)
            .ThenBy(t => t.CreatedAtUtc)
            .ThenBy(t => t.Id)
            .ToPagedListAsync(page, cancellationToken);

        return new PagedList<TaskView>(await ToViewsAsync(tasks.Items, cancellationToken), tasks.Page, tasks.PageSize, tasks.TotalCount);
    }

    public async Task<TaskView> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var (task, _) = await FindAsync(id, tracked: false, cancellationToken);
        return (await ToViewsAsync([task], cancellationToken)).Single();
    }

    /// <summary>
    /// The housekeepers of the user's hotel, or of the chosen hotel for a user of the whole network, to assign the
    /// tasks to (UC-15, step 2).
    /// </summary>
    public async Task<IReadOnlyList<Housekeeper>> GetHousekeepersAsync(Guid? hotelId, CancellationToken cancellationToken)
    {
        var hotel = hotelId ?? scope.HotelId ?? throw new InvalidRequestException("HotelId", "Вкажіть готель.");
        scope.EnsureIncludes(hotel);
        return (await staff.GetHotelStaffAsync(hotel, RoleCodes.Housekeeper, cancellationToken))
            .Select(s => new Housekeeper(s.Id, s.FullName))
            .ToList();
    }

    /// <summary>A routine or deep cleaning planned by hand (FR-27, UC-15); the system alone creates tasks after departure.</summary>
    public async Task<TaskView> CreateAsync(NewTaskData data, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(data.RoomId, cancellationToken);
        if (!room.IsActive)
        {
            throw new DomainException($"Номер {room.Number} деактивовано: завдання для нього не створюються.");
        }

        var task = new HousekeepingTask(
            room.Id, data.Type, Now(), createdByUserId: currentUser.UserId, priority: data.Priority, dueAtUtc: data.DueAtUtc, notes: Text.OrNull(data.Notes));
        db.HousekeepingTasks.Add(task);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Cleaning task {TaskId} ({Type}) created for room {RoomId}.", task.Id, task.Type, room.Id);
        return await GetAsync(task.Id, cancellationToken);
    }

    /// <summary>
    /// Assigns the task to a housekeeper of the room's hotel, or reassigns it (UC-15, A1); the audit log records the
    /// change of the assignee.
    /// </summary>
    public async Task<TaskView> AssignAsync(Guid id, Guid housekeeperId, CancellationToken cancellationToken)
    {
        var (task, room) = await FindAsync(id, tracked: true, cancellationToken);
        var assignee = (await staff.GetStaffAsync([housekeeperId], cancellationToken)).SingleOrDefault();
        if (assignee is null || assignee.RoleCode != RoleCodes.Housekeeper || assignee.HotelId != room.HotelId || !assignee.IsActive)
        {
            throw new InvalidRequestException("AssignedToUserId", "Оберіть покоївку готелю цього номера з діючим обліковим записом.");
        }

        task.Assign(assignee.Id, Now());
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Cleaning task {TaskId} assigned to {UserId}.", task.Id, assignee.Id);
        return await GetAsync(task.Id, cancellationToken);
    }

    /// <summary>
    /// The front desk waits for a room that is not clean yet (UC-12 A1): the open cleaning tasks of the room get the high
    /// priority, so the housekeeper sees them first (UC-23). A room without an open task has nothing to hurry (409).
    /// </summary>
    public async Task<IReadOnlyList<TaskView>> MakeRoomUrgentAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var room = await FindRoomAsync(roomId, cancellationToken);
        var open = await db.HousekeepingTasks
            .Where(t => t.RoomId == room.Id
                        && (t.Status == HousekeepingTaskStatus.New
                            || t.Status == HousekeepingTaskStatus.Assigned
                            || t.Status == HousekeepingTaskStatus.InProgress))
            .ToListAsync(cancellationToken);
        if (open.Count == 0)
        {
            throw new DomainException($"Для номера {room.Number} немає відкритого завдання на прибирання.");
        }

        foreach (var task in open)
        {
            task.MakeUrgent();
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Cleaning of room {RoomId} made urgent: {Count} tasks.", room.Id, open.Count);
        return await ToViewsAsync(open, cancellationToken);
    }

    /// <summary>Assigned → InProgress by the housekeeper the task is assigned to (UC-14, step 1).</summary>
    public Task<TaskView> StartAsync(Guid id, CancellationToken cancellationToken)
        => DoAsync(id, HousekeepingTaskStatus.InProgress, (task, _, now, _) =>
        {
            EnsureAssignee(task);
            task.Start(now);
            return Task.CompletedTask;
        }, cancellationToken);

    /// <summary>
    /// InProgress → Done by the assignee (UC-14, steps 2–3). A room that needs cleaning becomes free in the same
    /// transaction (FR-29); an occupied room or one out of order stays as it is: a room is out of order exactly while
    /// it has an open fault, so a fault found during the cleaning keeps it from being sold (UC-14 A1).
    /// </summary>
    public Task<TaskView> CompleteAsync(Guid id, CancellationToken cancellationToken)
        => DoAsync(id, HousekeepingTaskStatus.Done, async (task, _, now, ct) =>
        {
            EnsureAssignee(task);
            task.Complete(now);
            if (await inventory.MarkRoomCleanAsync(task.RoomId, ct))
            {
                logger.LogInformation("Room {RoomId} is clean and free after task {TaskId}.", task.RoomId, task.Id);
            }
        }, cancellationToken);

    /// <summary>A needless task is cancelled, e.g. the guest extended the stay (UC-14 A2).</summary>
    public Task<TaskView> CancelAsync(Guid id, CancellationToken cancellationToken)
        => DoAsync(id, HousekeepingTaskStatus.Cancelled, (task, _, now, _) =>
        {
            task.Cancel(now);
            return Task.CompletedTask;
        }, cancellationToken);

    // One state change of a task in a transaction, repeated after a transient failure; verified by the new state.
    private async Task<TaskView> DoAsync(
        Guid id,
        HousekeepingTaskStatus newStatus,
        Func<HousekeepingTask, RoomInfo, DateTime, CancellationToken, Task> change,
        CancellationToken cancellationToken)
    {
        await db.ExecuteInTransactionAsync(
            async ct =>
            {
                var (task, room) = await FindAsync(id, tracked: true, ct);
                await change(task, room, Now(), ct);
                await db.SaveChangesAsync(ct);
                return task;
            },
            ct => db.HousekeepingTasks.AnyAsync(t => t.Id == id && t.Status == newStatus, ct),
            cancellationToken);

        logger.LogInformation("Cleaning task {TaskId} is {Status}.", id, newStatus);
        return await GetAsync(id, cancellationToken);
    }

    // A housekeeper starts and finishes only her own tasks; nobody else does them for her.
    private void EnsureAssignee(HousekeepingTask task)
    {
        if (task.AssignedToUserId is { } assignee && assignee != currentUser.UserId)
        {
            throw new DomainException("Завдання призначено іншій покоївці: почати чи завершити його може лише вона.");
        }
    }

    // A housekeeper sees only the tasks assigned to her (FR-28); a head housekeeper and a manager see the hotel's.
    private bool OnlyOwnTasks
        => currentUser.IsInRole(RoleCodes.Housekeeper)
           && !currentUser.IsInRole(RoleCodes.HeadHousekeeper)
           && !currentUser.IsInRole(RoleCodes.HotelManager);

    /// <summary>The task and its room; a task of another hotel, or another housekeeper's for a housekeeper, is not found.</summary>
    private async Task<(HousekeepingTask Task, RoomInfo Room)> FindAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        var query = tracked ? db.HousekeepingTasks : db.HousekeepingTasks.AsNoTracking();
        var task = await query.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (task is null || (OnlyOwnTasks && task.AssignedToUserId != currentUser.UserId))
        {
            throw NotFound();
        }

        var room = await inventory.FindRoomAsync(task.RoomId, cancellationToken);
        if (room is null || !scope.Includes(room.HotelId))
        {
            throw NotFound();
        }

        knownHotels.Remember(room.Id, room.HotelId);
        return (task, room);
    }

    private async Task<RoomInfo> FindRoomAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var room = await inventory.FindRoomAsync(roomId, cancellationToken);
        if (room is null || !scope.Includes(room.HotelId))
        {
            throw new NotFoundException("Номер не знайдено.");
        }

        knownHotels.Remember(room.Id, room.HotelId);
        return room;
    }

    private async Task<IReadOnlyList<TaskView>> ToViewsAsync(IReadOnlyList<HousekeepingTask> tasks, CancellationToken cancellationToken)
    {
        if (tasks.Count == 0)
        {
            return [];
        }

        var rooms = (await inventory.GetRoomsAsync(tasks.Select(t => t.RoomId).ToList(), cancellationToken)).ToDictionary(r => r.Id);
        var assignees = (await staff.GetStaffAsync(tasks.Select(t => t.AssignedToUserId).OfType<Guid>().ToList(), cancellationToken))
            .ToDictionary(s => s.Id, s => s.FullName);

        return tasks
            .Select(t => new TaskView(
                t,
                rooms[t.RoomId].HotelId,
                rooms[t.RoomId].Number,
                t.AssignedToUserId is { } userId ? assignees.GetValueOrDefault(userId) : null))
            .ToList();
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    private static NotFoundException NotFound() => new("Завдання на прибирання не знайдено.");
}
