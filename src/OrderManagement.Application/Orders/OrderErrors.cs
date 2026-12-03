using FluentValidation.Results;
using OrderManagement.Domain.Common;

namespace OrderManagement.Application.Orders;

public static class OrderErrors
{
    public static Error NotFound(Guid orderId) =>
        Error.NotFound("order.not_found", $"Order '{orderId}' was not found.");

    public static Error ProductsNotFound(IEnumerable<string> productIds) => Error.Unprocessable(
        "order.products_not_found",
        "One or more products do not exist.",
        new Dictionary<string, string[]> { ["productIds"] = productIds.ToArray() });

    public static Error InsufficientStock(IEnumerable<string> productIds) => Error.Conflict(
        "order.insufficient_stock",
        "There is not enough stock for one or more products.",
        new Dictionary<string, string[]> { ["productIds"] = productIds.ToArray() });

    public static Error IdempotencyKeyReused() => Error.Unprocessable(
        "order.idempotency_key_reused",
        "This Idempotency-Key was already used with a different request payload.");

    public static Error Validation(ValidationResult validation) => Error.Validation(
        "request.validation_failed",
        "One or more validation errors occurred.",
        validation.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray()));
}
