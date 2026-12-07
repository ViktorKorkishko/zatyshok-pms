using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Zatyshok.Domain.Common;

namespace Zatyshok.Infrastructure.Persistence;

/// <summary>
/// The own dispatcher of domain events (9.4.2), without third-party libraries. Before SaveChanges writes the
/// changes, it takes the events that the tracked entities have collected and passes each one to the handlers
/// registered for its type (<see cref="IDomainEventHandler{TEvent}"/>). The handlers work through the same
/// context, so what they add (a letter in the outbox) is written by the same SaveChanges, in the same
/// transaction, and is committed or rolled back together with the operation (NFR-04). A handler may cause
/// new events; they are passed on in the next round.
/// <para>
/// One dispatcher per context: it resolves the handlers from the service scope of the request, which also
/// owns the context, so the handlers share the context with the service that saves.
/// </para>
/// </summary>
internal sealed class DomainEventDispatcher(IServiceProvider services) : SaveChangesInterceptor
{
    // Handlers that keep causing events to each other would otherwise never let the save finish.
    private const int MaxRounds = 10;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
        {
            await DispatchAsync(context, cancellationToken);
        }

        return result;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        // The handlers are asynchronous (they read other modules through their contracts), and blocking on
        // them could deadlock; every service saves with SaveChangesAsync.
        if (eventData.Context is { } context && TakeEvents(context).Count > 0)
        {
            throw new InvalidOperationException("Entities with domain events must be saved with SaveChangesAsync.");
        }

        return result;
    }

    private async Task DispatchAsync(DbContext context, CancellationToken cancellationToken)
    {
        for (var round = 1; ; round++)
        {
            var events = TakeEvents(context);
            if (events.Count == 0)
            {
                return;
            }

            if (round > MaxRounds)
            {
                throw new InvalidOperationException(
                    $"Domain event handlers still cause new events after {MaxRounds} rounds: {string.Join(", ", events.Select(e => e.GetType().Name))}.");
            }

            foreach (var domainEvent in events)
            {
                var invoker = (IHandlerInvoker)Activator.CreateInstance(typeof(HandlerInvoker<>).MakeGenericType(domainEvent.GetType()))!;
                await invoker.InvokeAsync(services, domainEvent, cancellationToken);
            }
        }
    }

    // Entries() runs DetectChanges, so an entity added or changed since the last call is seen too.
    private static List<IDomainEvent> TakeEvents(DbContext context)
        => context.ChangeTracker.Entries<IHasDomainEvents>()
            .SelectMany(entry => entry.Entity.TakeDomainEvents())
            .ToList();

    private interface IHandlerInvoker
    {
        Task InvokeAsync(IServiceProvider services, IDomainEvent domainEvent, CancellationToken cancellationToken);
    }

    // Calls the handlers of one event type without reflection on every call: the event's runtime type picks
    // the closed generic type, and the handlers come from the container by their interface.
    private sealed class HandlerInvoker<TEvent> : IHandlerInvoker
        where TEvent : IDomainEvent
    {
        public async Task InvokeAsync(IServiceProvider services, IDomainEvent domainEvent, CancellationToken cancellationToken)
        {
            foreach (var handler in services.GetServices<IDomainEventHandler<TEvent>>())
            {
                await handler.HandleAsync((TEvent)domainEvent, cancellationToken);
            }
        }
    }
}
