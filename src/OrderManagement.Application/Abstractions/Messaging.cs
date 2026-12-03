using OrderManagement.Domain.Common;

namespace OrderManagement.Application.Abstractions;

/// <summary>
/// Handles a domain event asynchronously, after the change that raised it was committed.
/// Delivery is at-least-once (transactional outbox), so handlers must be idempotent.
/// Handlers do not save: the outbox processor saves their changes together with the
/// "message processed" mark, in a single transaction.
/// </summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken);
}
