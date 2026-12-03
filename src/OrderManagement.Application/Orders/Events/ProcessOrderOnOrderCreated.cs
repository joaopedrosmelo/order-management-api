using Microsoft.Extensions.Logging;
using OrderManagement.Application.Abstractions;
using OrderManagement.Domain.Orders;

namespace OrderManagement.Application.Orders.Events;

/// <summary>
/// Asynchronous order processing. Runs after the order was committed, outside the HTTP request.
/// Here it confirms the order (stock is already reserved); in a real system this is where payment
/// authorization, fraud checks or a call to the warehouse would happen.
/// Idempotent: only a Pending order is confirmed, so a redelivered or late message
/// (e.g. the order was cancelled meanwhile) is a no-op.
/// </summary>
public sealed class ProcessOrderOnOrderCreated(
    IOrderRepository orders,
    TimeProvider clock,
    ILogger<ProcessOrderOnOrderCreated> logger) : IDomainEventHandler<OrderCreatedEvent>
{
    public async Task HandleAsync(OrderCreatedEvent domainEvent, CancellationToken cancellationToken)
    {
        var order = await orders.GetByIdAsync(domainEvent.OrderId, cancellationToken);
        if (order is null)
        {
            logger.LogWarning("Order {OrderId} from OrderCreated event no longer exists", domainEvent.OrderId);
            return;
        }

        if (order.Status != OrderStatus.Pending)
        {
            logger.LogInformation(
                "Order {OrderId} is {Status}; skipping confirmation",
                order.Id,
                order.Status);
            return;
        }

        order.Confirm(clock.GetUtcNow().UtcDateTime);
        logger.LogInformation("Order {OrderId} confirmed", order.Id);
    }
}
