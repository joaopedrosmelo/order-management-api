using OrderManagement.Domain.Common;

namespace OrderManagement.Domain.Orders;

public sealed record OrderCreatedEvent(Guid OrderId, string CustomerId, decimal TotalAmount, DateTime OccurredAt) : IDomainEvent;

public sealed record OrderConfirmedEvent(Guid OrderId, DateTime OccurredAt) : IDomainEvent;

public sealed record OrderShippedEvent(Guid OrderId, DateTime OccurredAt) : IDomainEvent;

public sealed record OrderDeliveredEvent(Guid OrderId, DateTime OccurredAt) : IDomainEvent;

public sealed record OrderCancelledEvent(Guid OrderId, string CustomerId, DateTime OccurredAt) : IDomainEvent;
