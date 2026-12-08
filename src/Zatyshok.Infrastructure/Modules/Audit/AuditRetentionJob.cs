using Microsoft.EntityFrameworkCore;
using Zatyshok.Domain.Modules.Audit;
using Zatyshok.Infrastructure.Persistence;
using Zatyshok.Infrastructure.Scheduling;

namespace Zatyshok.Infrastructure.Modules.Audit;

/// <summary>
/// Deletes the audit entries older than 3 years (FR-04, NFR-10, table 12.13). The trigger of the log refuses to delete
/// a younger entry by the clock of the database, so the job keeps one more day: a Worker whose clock runs a little
/// ahead does not get its whole statement rejected.
/// </summary>
internal sealed class AuditRetentionJob(ZatyshokDbContext db, TimeProvider time) : IScheduledJob
{
    public const string Name = "audit-retention";

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var before = time.GetUtcNow().UtcDateTime.AddYears(-AuditLog.RetentionYears).AddDays(-1);
        return db.AuditLogs.Where(a => a.OccurredAtUtc < before).ExecuteDeleteAsync(cancellationToken);
    }
}
