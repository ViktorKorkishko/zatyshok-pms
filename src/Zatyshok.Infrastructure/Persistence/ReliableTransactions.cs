using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql.EntityFrameworkCore.PostgreSQL;

namespace Zatyshok.Infrastructure.Persistence;

/// <summary>
/// A transaction that is repeated after a transient failure (9.6, 10.2.2): a deadlock (40P01) between two
/// transactions that lock rows in different orders, or a lost connection, e.g. while the database fails over to
/// the standby. Npgsql itself does not repeat a failed command, so the operation runs inside the EF Core
/// execution strategy of Npgsql, which repeats the whole transaction up to <see cref="MaxRetryCount"/> times.
/// Serialization failures (40001) do not happen at READ COMMITTED (9.6) and need nothing here.
/// <para>
/// A failure of the commit itself is ambiguous: the database may have committed before the connection broke. The
/// strategy then asks <c>verifySucceeded</c> whether the change is in the database before it repeats anything,
/// and an operation that creates a row takes its id from the caller, so a repetition cannot insert a second copy
/// (the primary key rejects it).
/// </para>
/// </summary>
public static class ReliableTransactions
{
    /// <summary>How many times a failed transaction is repeated.</summary>
    public const int MaxRetryCount = 3;

    /// <summary>
    /// The longest pause before a repetition. A booking is an interactive request, so the strategy's default of
    /// 30 s would leave the operator waiting; the pauses grow from 0 up to this value.
    /// </summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Runs <paramref name="operation"/> in a READ COMMITTED transaction and commits it, repeating both after a
    /// transient failure. Every attempt starts with an empty change tracker, so the operation reads the rows
    /// again and repeats its changes on them, not on the entities of the failed attempt.
    /// </summary>
    /// <param name="verifySucceeded">Whether the change of the operation is already in the database; asked only after a failed commit.</param>
    public static Task<TResult> ExecuteInTransactionAsync<TResult>(
        this ZatyshokDbContext db,
        Func<CancellationToken, Task<TResult>> operation,
        Func<CancellationToken, Task<bool>> verifySucceeded,
        CancellationToken cancellationToken)
    {
        // A strategy of its own rather than EnableRetryOnFailure for the whole context: the services of the other
        // modules open transactions themselves (RateLock), which a retrying strategy of the context would forbid.
        var strategy = new NpgsqlRetryingExecutionStrategy(db, MaxRetryCount, MaxRetryDelay, errorCodesToAdd: null);

        return strategy.ExecuteInTransactionAsync<Attempt<TResult>, TResult>(
            new Attempt<TResult>(db, operation, verifySucceeded),
            async (attempt, token) =>
            {
                attempt.Db.ChangeTracker.Clear();
                return await attempt.Operation(token);
            },
            (attempt, token) => attempt.VerifySucceeded(token),
            IsolationLevel.ReadCommitted,
            cancellationToken);
    }

    private sealed record Attempt<TResult>(
        ZatyshokDbContext Db,
        Func<CancellationToken, Task<TResult>> Operation,
        Func<CancellationToken, Task<bool>> VerifySucceeded);
}
