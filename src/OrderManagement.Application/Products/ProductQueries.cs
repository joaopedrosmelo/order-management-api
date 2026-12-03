namespace OrderManagement.Application.Products;

public sealed record ProductDto(string Id, string Name, decimal UnitPrice, int StockQuantity);

public interface IProductQueries
{
    Task<IReadOnlyList<ProductDto>> ListAsync(CancellationToken cancellationToken);
}
