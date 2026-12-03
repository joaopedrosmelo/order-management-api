using OrderManagement.Domain.Common;

namespace OrderManagement.Domain.Orders;

public sealed class Order : AggregateRoot
{
    public const int MaxItems = 50;
    public const int MaxQuantityPerItem = 1000;
    public const int MaxCustomerIdLength = 64;
    public const int MaxIdempotencyKeyLength = 100;

    private readonly List<OrderItem> _items = [];

    // Required by EF Core.
    private Order()
    {
    }

    public Guid Id { get; private set; }

    public string CustomerId { get; private set; } = null!;

    public OrderStatus Status { get; private set; }

    public decimal TotalAmount { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? UpdatedAt { get; private set; }

    /// <summary>Client-supplied key that makes order creation idempotent (unique per customer).</summary>
    public string IdempotencyKey { get; private set; } = null!;

    /// <summary>Fingerprint of the request that created the order, used to detect a key reused with another payload.</summary>
    public string RequestHash { get; private set; } = null!;

    /// <summary>Optimistic concurrency token, incremented on every state change.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<OrderItem> Items => _items.AsReadOnly();

    public bool CanBeCancelled => Status is OrderStatus.Pending or OrderStatus.Confirmed;

    public static Order Create(
        string customerId,
        string idempotencyKey,
        string requestHash,
        IReadOnlyCollection<OrderLine> lines,
        DateTime now)
    {
        if (string.IsNullOrWhiteSpace(customerId) || customerId.Length > MaxCustomerIdLength)
        {
            throw new DomainException("Customer id is required and must have at most 64 characters.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            throw new DomainException("Idempotency key is required and must have at most 100 characters.");
        }

        if (lines.Count == 0)
        {
            throw new DomainException("An order must contain at least one item.");
        }

        if (lines.Count > MaxItems)
        {
            throw new DomainException($"An order cannot contain more than {MaxItems} distinct products.");
        }

        if (lines.Select(l => l.ProductId).Distinct(StringComparer.Ordinal).Count() != lines.Count)
        {
            throw new DomainException("Each product can appear only once per order.");
        }

        var order = new Order
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(now, TimeSpan.Zero)),
            CustomerId = customerId,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            Status = OrderStatus.Pending,
            CreatedAt = now,
            Version = 1,
        };

        foreach (var line in lines)
        {
            if (line.Quantity is <= 0 or > MaxQuantityPerItem)
            {
                throw new DomainException($"Quantity must be between 1 and {MaxQuantityPerItem}.");
            }

            if (line.UnitPrice < 0)
            {
                throw new DomainException("Unit price cannot be negative.");
            }

            order._items.Add(new OrderItem(order.Id, line.ProductId, line.Quantity, line.UnitPrice));
        }

        order.TotalAmount = order._items.Sum(i => i.Subtotal);
        order.Raise(new OrderCreatedEvent(order.Id, order.CustomerId, order.TotalAmount, now));
        return order;
    }

    public Result Confirm(DateTime now)
    {
        if (Status != OrderStatus.Pending)
        {
            return InvalidTransition(OrderStatus.Confirmed);
        }

        ChangeStatus(OrderStatus.Confirmed, now);
        Raise(new OrderConfirmedEvent(Id, now));
        return Result.Success();
    }

    public Result Ship(DateTime now)
    {
        if (Status != OrderStatus.Confirmed)
        {
            return InvalidTransition(OrderStatus.Shipped);
        }

        ChangeStatus(OrderStatus.Shipped, now);
        Raise(new OrderShippedEvent(Id, now));
        return Result.Success();
    }

    public Result Deliver(DateTime now)
    {
        if (Status != OrderStatus.Shipped)
        {
            return InvalidTransition(OrderStatus.Delivered);
        }

        ChangeStatus(OrderStatus.Delivered, now);
        Raise(new OrderDeliveredEvent(Id, now));
        return Result.Success();
    }

    public Result Cancel(DateTime now)
    {
        if (!CanBeCancelled)
        {
            return Error.Conflict(
                OrderErrorCodes.NotCancellable,
                $"Order cannot be cancelled because its status is '{Status}'.");
        }

        ChangeStatus(OrderStatus.Cancelled, now);
        Raise(new OrderCancelledEvent(Id, CustomerId, now));
        return Result.Success();
    }

    private void ChangeStatus(OrderStatus status, DateTime now)
    {
        Status = status;
        UpdatedAt = now;
        Version++;
    }

    private Error InvalidTransition(OrderStatus target) => Error.Conflict(
        OrderErrorCodes.InvalidStatusTransition,
        $"Order cannot move from '{Status}' to '{target}'.");
}

public static class OrderErrorCodes
{
    public const string NotCancellable = "order.not_cancellable";
    public const string InvalidStatusTransition = "order.invalid_status_transition";
}
