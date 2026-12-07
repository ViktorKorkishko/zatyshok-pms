using Microsoft.EntityFrameworkCore;
using Npgsql;
using Zatyshok.Domain.Modules.Guests;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Tests.Integration;

/// <summary>
/// The repeated transaction of 9.6 and 10.2.2: a transient failure (a deadlock) repeats the whole transaction,
/// an error in the data (a violated unique key) does not, and every attempt starts with an empty change tracker.
/// </summary>
public class ReliableTransactionsTests(PostgresDatabaseFixture database) : IClassFixture<PostgresDatabaseFixture>
{
    [Fact]
    public async Task DeadlockRepeatsTheTransactionFromAnEmptyChangeTracker()
    {
        await using var db = database.CreateDbContext();
        var lastName = $"Повтор {TestData.Unique()}";
        var attempts = 0;

        var saved = await db.ExecuteInTransactionAsync(
            async token =>
            {
                attempts++;
                Assert.Empty(db.ChangeTracker.Entries());
                db.Guests.Add(new Guest { LastName = lastName, FirstName = "Іван" });
                if (attempts == 1)
                {
                    throw new PostgresException("deadlock detected", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);
                }

                return await db.SaveChangesAsync(token);
            },
            _ => Task.FromResult(false),
            CancellationToken.None);

        Assert.Equal(1, saved);
        Assert.Equal(2, attempts);
        await using var check = database.CreateDbContext();
        Assert.Equal(1, await check.Guests.CountAsync(g => g.LastName == lastName));
    }

    [Fact]
    public async Task ErrorInTheDataIsNotRepeated()
    {
        await using var db = database.CreateDbContext();
        var attempts = 0;

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteInTransactionAsync<int>(
            _ =>
            {
                attempts++;
                throw new PostgresException("duplicate key value", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation);
            },
            _ => Task.FromResult(false),
            CancellationToken.None));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task TransientFailureIsRepeatedAtMostMaxRetryCountTimes()
    {
        await using var db = database.CreateDbContext();
        var attempts = 0;

        await Assert.ThrowsAnyAsync<Exception>(() => db.ExecuteInTransactionAsync<int>(
            _ =>
            {
                attempts++;
                throw new PostgresException("deadlock detected", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);
            },
            _ => Task.FromResult(false),
            CancellationToken.None));

        Assert.Equal(ReliableTransactions.MaxRetryCount + 1, attempts);
    }
}
