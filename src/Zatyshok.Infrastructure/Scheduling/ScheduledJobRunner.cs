using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Scheduling;

/// <summary>The result of a job in one pass.</summary>
/// <param name="Ran">False when another Worker was running the same job, so this one skipped it.</param>
/// <param name="Processed">Records changed or deleted; 0 when the job failed.</param>
public sealed record JobRun(string Name, bool Ran, bool Succeeded, int Processed);

/// <summary>
/// Runs the registered jobs one after another, each in a service scope of its own. While a job runs, its Worker holds
/// a PostgreSQL advisory lock named after the job, on a connection of its own: a second Worker (two replicas, or the
/// old and the new one during a deployment) skips the job instead of doing the same records at the same time. The
/// lock is released at the end, and PostgreSQL releases it anyway when the connection of a stopped Worker breaks.
/// </summary>
public sealed class ScheduledJobRunner(
    IEnumerable<ScheduledJobRegistration> jobs,
    IServiceScopeFactory scopes,
    ILogger<ScheduledJobRunner> logger)
{
    public IReadOnlyList<ScheduledJobRegistration> Jobs { get; } = jobs.ToList();

    public async Task<IReadOnlyList<JobRun>> RunAllAsync(CancellationToken cancellationToken)
    {
        var runs = new List<JobRun>();
        foreach (var job in Jobs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            runs.Add(await RunAsync(job, cancellationToken));
        }

        return runs;
    }

    public async Task<JobRun> RunAsync(ScheduledJobRegistration job, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var connectionString = scope.ServiceProvider.GetRequiredService<ZatyshokDbContext>().Database.GetConnectionString();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var key = LockKey(job.Name);
        if (!await ScalarAsync<bool>(connection, "SELECT pg_try_advisory_lock(@key)", key, cancellationToken))
        {
            logger.LogInformation("Job {Job} skipped: another Worker is running it.", job.Name);
            return new JobRun(job.Name, Ran: false, Succeeded: true, Processed: 0);
        }

        try
        {
            var processed = await ((IScheduledJob)scope.ServiceProvider.GetRequiredService(job.JobType)).RunAsync(cancellationToken);
            logger.LogInformation("Job {Job} done: {Processed} records.", job.Name, processed);
            return new JobRun(job.Name, Ran: true, Succeeded: true, processed);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Job {Job} failed; the next pass will run it again.", job.Name);
            return new JobRun(job.Name, Ran: true, Succeeded: false, Processed: 0);
        }
        finally
        {
            // Not cancellable: the connection goes back to the pool and must not keep the lock.
            await ScalarAsync<bool>(connection, "SELECT pg_advisory_unlock(@key)", key, CancellationToken.None);
        }
    }

    /// <summary>The 64-bit key of the advisory lock of a job: the first bytes of a hash of its name.</summary>
    public static long LockKey(string jobName)
        => BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes("zatyshok-job:" + jobName)), 0);

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, long key, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("key", key);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
