using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Audit.Contracts;
using Zatyshok.Domain.Modules.Bookings.Events;
using Zatyshok.Domain.Modules.Housekeeping;
using Zatyshok.Infrastructure.Common;

namespace Zatyshok.Infrastructure.Modules.Housekeeping;

/// <summary>Services of the module «Обслуговування номерів» (table 9.6): cleaning tasks and faults of rooms.</summary>
public static class HousekeepingModule
{
    public static IServiceCollection AddHousekeepingModule(this IServiceCollection services)
    {
        services.AddScoped<HousekeepingTaskService>();
        services.AddScoped<MaintenanceIssueService>();

        // Table 9.7: the task after departure is made in the transaction of the check-out.
        services.AddScoped<IDomainEventHandler<BookingCompleted>, CleaningAfterDeparture>();

        // UC-15 A1: an assignment and a reassignment go to the audit log. A task knows its room, not the hotel; the
        // services that load the room remember its hotel for the entry.
        services.AddSingleton(AuditedEntity.Of<HousekeepingTask>((task, scope) => scope.GetRequiredService<KnownHotels>().Find(task.RoomId)));
        return services;
    }
}
