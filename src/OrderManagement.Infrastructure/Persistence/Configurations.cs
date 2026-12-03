using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderManagement.Domain.Orders;
using OrderManagement.Domain.Products;
using OrderManagement.Infrastructure.Outbox;

namespace OrderManagement.Infrastructure.Persistence;

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", t =>
        {
            t.HasCheckConstraint("CK_Products_StockQuantity_NonNegative", "\"StockQuantity\" >= 0");
            t.HasCheckConstraint("CK_Products_UnitPrice_NonNegative", "\"UnitPrice\" >= 0");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasMaxLength(Product.MaxIdLength);
        builder.Property(p => p.Name).HasMaxLength(200).IsRequired();

        // Demo catalog so the API can be exercised right after the first migration.
        builder.HasData(
            new { Id = "PROD-001", Name = "Wireless Mouse", UnitPrice = 50.00m, StockQuantity = 100 },
            new { Id = "PROD-002", Name = "USB-C Cable", UnitPrice = 50.00m, StockQuantity = 100 },
            new { Id = "PROD-003", Name = "Mechanical Keyboard", UnitPrice = 129.90m, StockQuantity = 25 },
            new { Id = "PROD-004", Name = "27\" Monitor", UnitPrice = 899.00m, StockQuantity = 5 },
            new { Id = "PROD-005", Name = "Webcam (out of stock)", UnitPrice = 75.50m, StockQuantity = 0 });
    }
}

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("Orders", t =>
            t.HasCheckConstraint("CK_Orders_TotalAmount_NonNegative", "\"TotalAmount\" >= 0"));

        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.CustomerId).HasMaxLength(Order.MaxCustomerIdLength).IsRequired();
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(o => o.IdempotencyKey).HasMaxLength(Order.MaxIdempotencyKeyLength).IsRequired();
        builder.Property(o => o.RequestHash).HasMaxLength(64).IsRequired();
        builder.Property(o => o.Version).IsConcurrencyToken();

        builder.Ignore(o => o.DomainEvents);
        builder.Ignore(o => o.CanBeCancelled);

        builder.HasMany(o => o.Items)
            .WithOne()
            .HasForeignKey(i => i.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(o => o.Items).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Idempotency: the database guarantees one order per (customer, key), even under concurrency.
        builder.HasIndex(o => new { o.CustomerId, o.IdempotencyKey }).IsUnique();

        // Covers "list a customer's orders, newest first" (filter + sort + pagination).
        builder.HasIndex(o => new { o.CustomerId, o.CreatedAt }).IsDescending(false, true);
    }
}

internal sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("OrderItems", t =>
        {
            t.HasCheckConstraint("CK_OrderItems_Quantity_Positive", "\"Quantity\" > 0");
            t.HasCheckConstraint("CK_OrderItems_UnitPrice_NonNegative", "\"UnitPrice\" >= 0");
        });

        builder.HasKey(i => new { i.OrderId, i.ProductId });
        builder.Property(i => i.ProductId).HasMaxLength(Product.MaxIdLength);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(i => i.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Type).HasMaxLength(200).IsRequired();
        builder.Property(m => m.Content).IsRequired();
        builder.Property(m => m.LastError).HasMaxLength(OutboxMessage.MaxErrorLength);

        // Partial index: the processor only ever scans unprocessed messages.
        builder.HasIndex(m => m.OccurredAt)
            .HasFilter("\"ProcessedAt\" IS NULL")
            .HasDatabaseName("IX_OutboxMessages_Pending");
    }
}
