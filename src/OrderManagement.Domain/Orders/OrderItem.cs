namespace OrderManagement.Domain.Orders;

/// <summary>
/// An order line. The unit price is a snapshot of the product price when the order was placed,
/// so later price changes do not alter existing orders.
/// </summary>
public sealed class OrderItem
{
    // Required by EF Core.
    private OrderItem()
    {
    }

    internal OrderItem(Guid orderId, string productId, int quantity, decimal unitPrice)
    {
        OrderId = orderId;
        ProductId = productId;
        Quantity = quantity;
        UnitPrice = unitPrice;
        Subtotal = Money.Round(unitPrice * quantity);
    }

    public Guid OrderId { get; private set; }

    public string ProductId { get; private set; } = null!;

    public int Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    public decimal Subtotal { get; private set; }
}

/// <summary>A product, quantity and price used to build an order.</summary>
public sealed record OrderLine(string ProductId, int Quantity, decimal UnitPrice);

internal static class Money
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
