using OrderManagement.Domain.Common;

namespace OrderManagement.Domain.Products;

/// <summary>
/// A sellable product. Stock is changed with atomic, conditional database updates
/// (see IProductRepository) instead of through this entity, so concurrent orders
/// can never oversell it.
/// </summary>
public sealed class Product
{
    public const int MaxIdLength = 64;

    // Required by EF Core.
    private Product()
    {
    }

    public Product(string id, string name, decimal unitPrice, int stockQuantity)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaxIdLength)
        {
            throw new DomainException("Product id is required and must have at most 64 characters.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Product name is required.");
        }

        if (unitPrice < 0)
        {
            throw new DomainException("Unit price cannot be negative.");
        }

        if (stockQuantity < 0)
        {
            throw new DomainException("Stock quantity cannot be negative.");
        }

        Id = id;
        Name = name;
        UnitPrice = unitPrice;
        StockQuantity = stockQuantity;
    }

    public string Id { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public decimal UnitPrice { get; private set; }

    public int StockQuantity { get; private set; }
}
