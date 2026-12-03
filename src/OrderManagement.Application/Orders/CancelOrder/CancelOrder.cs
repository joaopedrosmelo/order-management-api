using Microsoft.Extensions.Logging;
using OrderManagement.Application.Abstractions;
using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;

namespace OrderManagement.Application.Orders.CancelOrder;

public sealed record CancelOrderCommand(Guid OrderId);

public sealed class CancelOrderHandler(
    IOrderRepository orders,
    IProductRepository products,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    ILogger<CancelOrderHandler> logger)
{
    public async Task<Result<OrderDto>> HandleAsync(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await orders.GetByIdAsync(command.OrderId, cancellationToken);
        if (order is null)
        {
            return OrderErrors.NotFound(command.OrderId);
        }

        // Cancelling is idempotent: repeating the request returns the cancelled order and
        // does not release the stock a second time.
        if (order.Status == OrderStatus.Cancelled)
        {
            return order.ToDto();
        }

        return await unitOfWork.ExecuteInTransactionAsync<OrderDto>(
            async ct =>
            {
                var cancellation = order.Cancel(clock.GetUtcNow().UtcDateTime);
                if (cancellation.IsFailure)
                {
                    return cancellation.Error!;
                }

                foreach (var item in order.Items.OrderBy(i => i.ProductId, StringComparer.Ordinal))
                {
                    await products.ReleaseStockAsync(item.ProductId, item.Quantity, ct);
                }

                // The order version is checked here: if another request changed the order in the
                // meantime, this throws and the stock release above is rolled back.
                await unitOfWork.SaveChangesAsync(ct);

                logger.LogInformation("Order {OrderId} cancelled", order.Id);
                return order.ToDto();
            },
            cancellationToken);
    }
}
