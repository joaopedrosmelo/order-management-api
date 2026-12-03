namespace OrderManagement.Api.Contracts;

/// <summary>Request to create an order. Prices are not accepted: the backend uses catalog prices.</summary>
/// <param name="CustomerId">Customer identifier, e.g. "CUST-1001".</param>
/// <param name="Items">One or more products and quantities. Repeated products are merged.</param>
public sealed record CreateOrderRequest(string? CustomerId, IReadOnlyList<CreateOrderItemRequest>? Items);

/// <param name="ProductId">Product identifier, e.g. "PROD-001".</param>
/// <param name="Quantity">Units to order (1 to 1000).</param>
public sealed record CreateOrderItemRequest(string? ProductId, int? Quantity);
