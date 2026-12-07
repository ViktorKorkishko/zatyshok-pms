namespace Zatyshok.Domain.Common;

/// <summary>
/// Something that happened in a module and that another module reacts to (9.4.2, table 9.7), e.g. a
/// confirmed booking, after which Notifications queues a letter. An event is a record of plain values: the
/// handlers of other modules see it through the Events namespace of the publisher, not its entities.
/// </summary>
public interface IDomainEvent
{
    /// <summary>When the change happened, the time the service passed to the entity method.</summary>
    DateTime OccurredAtUtc { get; }
}

/// <summary>
/// An entity that collects domain events in its methods. The dispatcher takes them before SaveChanges writes
/// the changes and passes them to the handlers in the same transaction (9.4.2).
/// </summary>
public interface IHasDomainEvents
{
    /// <summary>The events collected since the last call, in the order they happened; they are forgotten, so each is dispatched once.</summary>
    IReadOnlyList<IDomainEvent> TakeDomainEvents();
}

/// <summary>
/// The reaction of a module to an event of type <typeparamref name="TEvent"/> (table 9.7). A handler only
/// writes to the database through the same context, e.g. a letter to the outbox; anything outside the
/// database (sending the letter) is done later by the Worker, so a failure there cannot undo the operation (АР-05).
/// </summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken);
}
