using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.Extensions.Logging;
using OrderManagement.Application.Abstractions;
using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;

namespace OrderManagement.Application.Orders.CreateOrder;

public sealed record CreateOrderCommand(string? CustomerId, IReadOnlyList<CreateOrderItem>? Items, string? IdempotencyKey);

public sealed record CreateOrderItem(string? ProductId, int? Quantity);

/// <param name="Order">The created order, or the original order when the request was a retry.</param>
/// <param name="Replayed">True when the order already existed for this idempotency key.</param>
public sealed record CreateOrderResult(OrderDto Order, bool Replayed);

public sealed class CreateOrderCommandValidator : AbstractValidator<CreateOrderCommand>
{
    public CreateOrderCommandValidator()
    {
        RuleFor(x => x.IdempotencyKey)
            .NotEmpty().WithMessage("The Idempotency-Key header is required.")
            .MaximumLength(Order.MaxIdempotencyKeyLength);

        RuleFor(x => x.CustomerId)
            .NotEmpty()
            .MaximumLength(Order.MaxCustomerIdLength)
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("'Customer Id' may contain only letters, digits, '-' and '_'.");

        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("An order must contain at least one item.");

        RuleFor(x => x.Items!.Count)
            .LessThanOrEqualTo(Order.MaxItems)
            .OverridePropertyName(nameof(CreateOrderCommand.Items))
            .When(x => x.Items is not null);

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.ProductId).NotEmpty().MaximumLength(64);
            item.RuleFor(i => i.Quantity).NotNull().InclusiveBetween(1, Order.MaxQuantityPerItem);
        });
    }
}

public sealed class CreateOrderHandler(
    IOrderRepository orders,
    IProductRepository products,
    IUnitOfWork unitOfWork,
    IValidator<CreateOrderCommand> validator,
    TimeProvider clock,
    ILogger<CreateOrderHandler> logger)
{
    public async Task<Result<CreateOrderResult>> HandleAsync(CreateOrderCommand command, CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(command, cancellationToken);
        if (!validation.IsValid)
        {
            return OrderErrors.Validation(validation);
        }

        var customerId = command.CustomerId!.Trim();
        var idempotencyKey = command.IdempotencyKey!.Trim();

        // The same product sent twice becomes one line; sorting gives a stable fingerprint and a
        // consistent lock order on product rows (avoids deadlocks between concurrent orders).
        var requested = command.Items!
            .GroupBy(i => i.ProductId!.Trim(), StringComparer.Ordinal)
            .Select(g => (ProductId: g.Key, Quantity: g.Sum(i => i.Quantity!.Value)))
            .OrderBy(l => l.ProductId, StringComparer.Ordinal)
            .ToList();

        if (requested.Any(l => l.Quantity > Order.MaxQuantityPerItem))
        {
            return Error.Validation(
                "request.validation_failed",
                $"The total quantity of a product cannot exceed {Order.MaxQuantityPerItem}.");
        }

        var requestHash = ComputeRequestHash(customerId, requested);

        // 1. Idempotency: a retried request returns the order created by the first attempt.
        var existing = await orders.GetByIdempotencyKeyAsync(customerId, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, requestHash);
        }

        // 2. Products must exist; prices always come from the catalog, never from the client.
        var catalog = await products.GetByIdsAsync(requested.Select(l => l.ProductId).ToList(), cancellationToken);
        var missing = requested.Where(l => !catalog.ContainsKey(l.ProductId)).Select(l => l.ProductId).ToList();
        if (missing.Count > 0)
        {
            return OrderErrors.ProductsNotFound(missing);
        }

        // 3. Fast-fail stock check on the read model (the authoritative check is the atomic reservation below).
        var unavailable = requested
            .Where(l => catalog[l.ProductId].StockQuantity < l.Quantity)
            .Select(l => l.ProductId)
            .ToList();
        if (unavailable.Count > 0)
        {
            return OrderErrors.InsufficientStock(unavailable);
        }

        var lines = requested
            .Select(l => new OrderLine(l.ProductId, l.Quantity, catalog[l.ProductId].UnitPrice))
            .ToList();

        try
        {
            // 4. Reserve stock and persist the order + outbox message atomically.
            return await unitOfWork.ExecuteInTransactionAsync<CreateOrderResult>(
                async ct =>
                {
                    foreach (var line in lines)
                    {
                        if (!await products.TryReserveStockAsync(line.ProductId, line.Quantity, ct))
                        {
                            return OrderErrors.InsufficientStock([line.ProductId]);
                        }
                    }

                    var order = Order.Create(customerId, idempotencyKey, requestHash, lines, clock.GetUtcNow().UtcDateTime);
                    orders.Add(order);
                    await unitOfWork.SaveChangesAsync(ct);

                    logger.LogInformation(
                        "Order {OrderId} created for customer {CustomerId} with total {TotalAmount}",
                        order.Id,
                        order.CustomerId,
                        order.TotalAmount);

                    return new CreateOrderResult(order.ToDto(), Replayed: false);
                },
                cancellationToken);
        }
        catch (PersistenceConflictException)
        {
            // A concurrent request with the same idempotency key committed first and the unique
            // index rejected ours (our stock reservation was rolled back with the transaction).
            existing = await orders.GetByIdempotencyKeyAsync(customerId, idempotencyKey, cancellationToken);
            if (existing is null)
            {
                throw;
            }

            return Replay(existing, requestHash);
        }
    }

    private static Result<CreateOrderResult> Replay(Order existing, string requestHash) =>
        string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal)
            ? new CreateOrderResult(existing.ToDto(), Replayed: true)
            : OrderErrors.IdempotencyKeyReused();

    internal static string ComputeRequestHash(string customerId, IEnumerable<(string ProductId, int Quantity)> lines)
    {
        var canonical = $"{customerId}|{string.Join(';', lines.Select(l => $"{l.ProductId}:{l.Quantity}"))}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
