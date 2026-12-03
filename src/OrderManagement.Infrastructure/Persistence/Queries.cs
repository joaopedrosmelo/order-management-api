using Microsoft.EntityFrameworkCore;
using OrderManagement.Application.Orders;
using OrderManagement.Application.Orders.Queries;
using OrderManagement.Application.Products;

namespace OrderManagement.Infrastructure.Persistence;

internal sealed class OrderQueries(OrderManagementDbContext dbContext) : IOrderQueries
{
    public Task<OrderDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Orders
            .AsNoTracking()
            .Where(o => o.Id == id)
            .Select(o => new OrderDto(
                o.Id,
                o.CustomerId,
                o.Status,
                o.TotalAmount,
                o.CreatedAt,
                o.UpdatedAt,
                o.Items
                    .OrderBy(i => i.ProductId)
                    .Select(i => new OrderItemDto(i.ProductId, i.Quantity, i.UnitPrice, i.Subtotal))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<OrderSummaryDto>> ListByCustomerAsync(
        string customerId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Orders.AsNoTracking().Where(o => o.CustomerId == customerId);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = totalCount == 0
            ? []
            : await query
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(o => new OrderSummaryDto(o.Id, o.CustomerId, o.Status, o.TotalAmount, o.Items.Count, o.CreatedAt))
                .ToListAsync(cancellationToken);

        return new PagedResult<OrderSummaryDto>(items, page, pageSize, totalCount);
    }
}

internal sealed class ProductQueries(OrderManagementDbContext dbContext) : IProductQueries
{
    public async Task<IReadOnlyList<ProductDto>> ListAsync(CancellationToken cancellationToken) =>
        await dbContext.Products
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .Select(p => new ProductDto(p.Id, p.Name, p.UnitPrice, p.StockQuantity))
            .ToListAsync(cancellationToken);
}
