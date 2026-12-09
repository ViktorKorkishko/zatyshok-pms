using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Modules.Bookings;
using Zatyshok.Domain.Modules.Rooms;
using Zatyshok.Infrastructure.Modules.Bookings;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Tests.Integration.Worker;

/// <summary>
/// The scheduled jobs of the Worker (9.4.3): the no-shows (FR-15) by the date of the hotel, the room of a no-show
/// back to Free (FR-07), one Worker at a time under the advisory lock, and a failed job that does not stop the others.
/// Each test makes a hotel of its own; the jobs run «later» with a shifted clock.
/// </summary>
[Trait("Category", "Integration")]
public class NoShowJobTests(WorkerFixture worker) : IClassFixture<WorkerFixture>
{
    [Fact]
    public async Task ConfirmedBookingBecomesANoShowAfterTheCheckInDay()
    {
        var hotel = await CreateHotelAsync(roomCount: 2);
        var today = hotel.Today;
        var (arrivingToday, withRoom, later, unconfirmed) = (
            await SaveAsync(hotel, today, confirm: true),
            await SaveWithRoomAsync(hotel, hotel.Rooms[1]),
            await SaveAsync(hotel, today.AddDays(5), confirm: true),
            await SaveAsync(hotel, today, confirm: false));

        // On the check-in day nothing changes: the guest may still come.
        await RunNoShowsAsync(TimeSpan.Zero);
        Assert.Equal(BookingStatus.Confirmed, (await FindAsync(arrivingToday)).Status);

        await RunNoShowsAsync(TimeSpan.FromDays(2));

        var noShow = await FindAsync(arrivingToday);
        Assert.Equal(BookingStatus.NoShow, noShow.Status);
        var record = noShow.History.Single(h => h.EventType == BookingHistoryEventType.StatusChanged && h.NewValue == nameof(BookingStatus.NoShow));
        Assert.Null(record.AuthorUserId);

        var released = await FindAsync(withRoom);
        Assert.Equal((BookingStatus.NoShow, (Guid?)null), (released.Status, released.RoomId));
        Assert.Equal(RoomStatus.Free, (await FindRoomAsync(hotel.Rooms[1].Id)).Status);

        Assert.Equal(BookingStatus.Confirmed, (await FindAsync(later)).Status);
        Assert.Equal(BookingStatus.New, (await FindAsync(unconfirmed)).Status);
    }

    [Fact]
    public async Task SecondWorkerSkipsAJobThatIsRunning()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveAsync(hotel, hotel.Today, confirm: true);
        await using var services = worker.BuildServices(clock: new ShiftedClock(TimeSpan.FromDays(2)));
        var runner = services.GetRequiredService<ScheduledJobRunner>();
        var job = runner.Jobs.Single(j => j.Name == NoShowJob.Name);

        // Another Worker holds the lock of the job.
        await using var other = await worker.OpenConnectionAsync();
        await ExecuteAsync(other, $"SELECT pg_advisory_lock({ScheduledJobRunner.LockKey(NoShowJob.Name)})");

        var skipped = await runner.RunAsync(job, CancellationToken.None);
        Assert.Equal((false, 0), (skipped.Ran, skipped.Processed));
        Assert.Equal(BookingStatus.Confirmed, (await FindAsync(booking)).Status);

        // The other Worker is done.
        await ExecuteAsync(other, $"SELECT pg_advisory_unlock({ScheduledJobRunner.LockKey(NoShowJob.Name)})");
        var run = await runner.RunAsync(job, CancellationToken.None);
        Assert.True(run.Ran && run.Succeeded && run.Processed >= 1);
        Assert.Equal(BookingStatus.NoShow, (await FindAsync(booking)).Status);
    }

    [Fact]
    public async Task FailedJobDoesNotStopTheOthers()
    {
        var hotel = await CreateHotelAsync();
        var booking = await SaveAsync(hotel, hotel.Today, confirm: true);
        await using var services = worker.BuildServices(
            clock: new ShiftedClock(TimeSpan.FromDays(2)),
            configure: s => s.AddScheduledJob<FailingJob>("a-failing-job"));
        var runner = services.GetRequiredService<ScheduledJobRunner>();
        Assert.Equal("a-failing-job", runner.Jobs[^1].Name);

        var runs = await runner.RunAllAsync(CancellationToken.None);

        Assert.All(runs, r => Assert.True(r.Ran));
        Assert.False(runs.Single(r => r.Name == "a-failing-job").Succeeded);
        Assert.True(runs.Single(r => r.Name == NoShowJob.Name).Succeeded);
        Assert.Equal(BookingStatus.NoShow, (await FindAsync(booking)).Status);
    }

    private static async Task ExecuteAsync(Npgsql.NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteScalarAsync();
    }

    private async Task RunNoShowsAsync(TimeSpan shift)
    {
        await using var services = worker.BuildServices(clock: new ShiftedClock(shift));
        await worker.RunAsync(s => s.GetRequiredService<NoShowJob>().RunAsync(CancellationToken.None), services);
    }

    private async Task<TestHotel> CreateHotelAsync(int roomCount = 1)
    {
        await using var db = worker.CreateDbContext();
        return await TestData.CreateHotelAsync(db, roomCount);
    }

    private async Task<Guid> SaveAsync(TestHotel hotel, DateOnly checkIn, bool confirm)
    {
        await using var db = worker.CreateDbContext();
        var booking = TestData.NewBooking(hotel, checkIn);
        if (confirm)
        {
            booking.Confirm(null, DateTime.UtcNow);
        }

        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking.Id;
    }

    private async Task<Guid> SaveWithRoomAsync(TestHotel hotel, Room room)
    {
        await using var db = worker.CreateDbContext();
        var booking = TestData.ConfirmedWithRoom(hotel, room);
        db.Bookings.Add(booking);
        var tracked = await db.Rooms.SingleAsync(r => r.Id == room.Id);
        tracked.Reserve();
        await db.SaveChangesAsync();
        return booking.Id;
    }

    private async Task<Booking> FindAsync(Guid id)
    {
        await using var db = worker.CreateDbContext();
        return await db.Bookings.AsNoTracking().Include(b => b.History).SingleAsync(b => b.Id == id);
    }

    private async Task<Room> FindRoomAsync(Guid id)
    {
        await using var db = worker.CreateDbContext();
        return await db.Rooms.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    private sealed class FailingJob : IScheduledJob
    {
        public Task<int> RunAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Test failure.");
    }
}
