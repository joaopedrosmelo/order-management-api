using FluentValidation;
using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;

namespace OrderManagement.Application.Orders.Queries;

/// <summary>
/// Read side (CQRS): queries project straight to DTOs with no-tracking queries and never load
/// aggregates. Today it reads the same database; it could move to a replica or a dedicated
/// read model without touching the command side.
/// </summary>
public interface IOrderQueries
{
    Task<OrderDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<PagedResult<OrderSummaryDto>> ListByCustomerAsync(
        string customerId,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

public sealed record GetOrderByIdQuery(Guid OrderId);

public sealed class GetOrderByIdHandler(IOrderQueries queries)
{
    public async Task<Result<OrderDto>> HandleAsync(GetOrderByIdQuery query, CancellationToken cancellationToken)
    {
        var order = await queries.GetByIdAsync(query.OrderId, cancellationToken);
        return order is null ? OrderErrors.NotFound(query.OrderId) : order;
    }
}

public sealed record ListCustomerOrdersQuery(string? CustomerId, int Page = 1, int PageSize = 20);

public sealed class ListCustomerOrdersQueryValidator : AbstractValidator<ListCustomerOrdersQuery>
{
    public const int MaxPageSize = 100;

    public ListCustomerOrdersQueryValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().MaximumLength(Order.MaxCustomerIdLength);
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize);
    }
}

public sealed class ListCustomerOrdersHandler(IOrderQueries queries, IValidator<ListCustomerOrdersQuery> validator)
{
    public async Task<Result<PagedResult<OrderSummaryDto>>> HandleAsync(
        ListCustomerOrdersQuery query,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return OrderErrors.Validation(validation);
        }

        return await queries.ListByCustomerAsync(query.CustomerId!.Trim(), query.Page, query.PageSize, cancellationToken);
    }
}
