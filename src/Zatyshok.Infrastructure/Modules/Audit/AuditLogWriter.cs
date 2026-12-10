using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit;
using Zatyshok.Domain.Modules.Audit.Contracts;

namespace Zatyshok.Infrastructure.Modules.Audit;

/// <summary>
/// Writes the audit entries of the <see cref="AuditedEntity">audited entities</see> (FR-04) into the same save, so
/// an entry is committed or rolled back together with the change it describes (NFR-10). Each added, changed or
/// deleted entity gets one entry: Create, StatusChange (the Status field changed), Update or Delete, with the
/// fields as <c>{"Field": [old, new]}</c>. Personal values are written as «***» (NFR-09); the key, the
/// concurrency token and the skipped fields are not written, and a change of only those gives no entry.
/// <para>
/// It runs after the dispatcher of domain events, so it sees the changes of the handlers too. The author and the
/// request come from the user of the scope; outside a request (the Worker, the seed) the author is the system.
/// </para>
/// </summary>
internal sealed class AuditLogWriter(IServiceProvider scope) : SaveChangesInterceptor
{
    private const string Masked = "***";

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private Dictionary<Type, AuditedEntity>? _audited;

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Write(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Write(eventData.Context);
        return result;
    }

    private void Write(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        _audited ??= scope.GetServices<AuditedEntity>().ToDictionary(a => a.Type);
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => (Entry: e, Audited: _audited.GetValueOrDefault(e.Metadata.ClrType)))
            .Where(e => e.Audited is not null)
            .ToList();
        if (entries.Count == 0)
        {
            return;
        }

        var currentUser = scope.GetRequiredService<ICurrentUser>();
        var now = scope.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        foreach (var (entry, audited) in entries)
        {
            var changes = Changes(entry, audited!);
            if (entry.State == EntityState.Modified && changes.Count == 0)
            {
                continue;
            }

            context.Add(new AuditLog
            {
                OccurredAtUtc = now,
                UserId = currentUser.UserId,
                UserName = currentUser.FullName,
                HotelId = audited!.HotelOf(entry.Entity, scope),
                Action = ActionOf(entry, changes),
                EntityType = audited.Type.Name,
                EntityId = entry.Metadata.FindPrimaryKey()?.Properties is [var key] ? entry.Property(key.Name).CurrentValue as Guid? : null,
                Changes = changes.Count == 0 ? null : JsonSerializer.Serialize(changes, Json),
                CorrelationId = currentUser.CorrelationId,
            });
        }
    }

    private static AuditAction ActionOf(EntityEntry entry, Dictionary<string, object?[]> changes) => entry.State switch
    {
        EntityState.Added => AuditAction.Create,
        EntityState.Deleted => AuditAction.Delete,
        _ => changes.ContainsKey("Status") ? AuditAction.StatusChange : AuditAction.Update,
    };

    // A new entity: its values (a value the database generates on insert is not known yet and is left out); a
    // changed one: the modified fields whose value really changed; a deleted one: its last values.
    private static Dictionary<string, object?[]> Changes(EntityEntry entry, AuditedEntity audited)
    {
        var changes = new Dictionary<string, object?[]>(StringComparer.Ordinal);
        foreach (var property in entry.Properties)
        {
            var metadata = property.Metadata;
            if (metadata.IsPrimaryKey() || metadata.IsConcurrencyToken || metadata.IsShadowProperty()
                || audited.SkippedFields.Contains(metadata.Name))
            {
                continue;
            }

            var (before, after) = entry.State switch
            {
                EntityState.Added => (null, property.CurrentValue),
                EntityState.Deleted => (property.OriginalValue, null),
                _ => property.IsModified ? (property.OriginalValue, property.CurrentValue) : (null, null),
            };

            if (entry.State == EntityState.Modified && (!property.IsModified || Equals(before, after)))
            {
                continue;
            }

            if (entry.State == EntityState.Added && (after is null || IsGeneratedLater(metadata, after)))
            {
                continue;
            }

            if (entry.State == EntityState.Deleted && before is null)
            {
                continue;
            }

            changes[metadata.Name] = audited.PersonalFields.Contains(metadata.Name)
                ? [before is null ? null : Masked, after is null ? null : Masked]
                : [before, after];
        }

        return changes;
    }

    // E.g. the number of a booking from a sequence: the default CLR value is a placeholder until the insert.
    private static bool IsGeneratedLater(IProperty property, object value)
        => property.ValueGenerated.HasFlag(ValueGenerated.OnAdd)
            && property.ClrType.IsValueType
            && Equals(value, Activator.CreateInstance(property.ClrType));
}
