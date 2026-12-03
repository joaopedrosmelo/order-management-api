namespace OrderManagement.Domain.Common;

/// <summary>Marker for something meaningful that happened in the domain.</summary>
public interface IDomainEvent;

/// <summary>
/// Base class for aggregate roots. Events raised here are persisted to the outbox in the same
/// transaction as the aggregate state change, and dispatched asynchronously afterwards.
/// </summary>
public abstract class AggregateRoot
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void ClearDomainEvents() => _domainEvents.Clear();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);
}

/// <summary>Thrown when a domain invariant would be violated. Indicates a programming error.</summary>
public sealed class DomainException(string message) : Exception(message);
