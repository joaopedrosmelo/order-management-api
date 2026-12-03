namespace OrderManagement.Domain.Orders;

/// <summary>
/// Lifecycle: Pending → Confirmed → Shipped → Delivered.
/// Pending and Confirmed orders can be cancelled; Shipped and Delivered orders cannot.
/// </summary>
public enum OrderStatus
{
    Pending,
    Confirmed,
    Shipped,
    Delivered,
    Cancelled,
}
