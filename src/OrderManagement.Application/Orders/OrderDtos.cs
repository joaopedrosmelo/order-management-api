using OrderManagement.Domain.Orders;

namespace OrderManagement.Application.Orders;

public sealed record OrderDto(
    Guid Id,
    string CustomerId,
    OrderStatus Status,
    decimal TotalAmount,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<OrderItemDto> Items);

public sealed record OrderItemDto(string ProductId, int Quantity, decimal UnitPrice, decimal Subtotal);

public sealed record OrderSummaryDto(
    Guid Id,
    string CustomerId,
    OrderStatus Status,
    decimal TotalAmount,
    int ItemCount,
    DateTime CreatedAt);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

internal static class OrderMappings
{
    public static OrderDto ToDto(this Order order) => new(
        order.Id,
        order.CustomerId,
        order.Status,
        order.TotalAmount,
        order.CreatedAt,
        order.UpdatedAt,
        order.Items
            .OrderBy(i => i.ProductId, StringComparer.Ordinal)
            .Select(i => new OrderItemDto(i.ProductId, i.Quantity, i.UnitPrice, i.Subtotal))
            .ToList());
}
