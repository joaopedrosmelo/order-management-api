using OrderManagement.Domain.Common;
using OrderManagement.Domain.Orders;
using OrderManagement.Domain.Products;

namespace OrderManagement.Application.Abstractions;

/// <summary>Write-side access to the Order aggregate.</summary>
public interface IOrderRepository
{
    /// <summary>Loads an order (with its items) for modification.</summary>
    Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<Order?> GetByIdempotencyKeyAsync(string customerId, string idempotencyKey, CancellationToken cancellationToken);

    void Add(Order order);
}

public interface IProductRepository
{
    Task<IReadOnlyDictionary<string, Product>> GetByIdsAsync(
        IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically decrements stock only if enough units are available
    /// (<c>UPDATE ... SET stock = stock - @q WHERE id = @id AND stock &gt;= @q</c>).
    /// Returns false when there is not enough stock. Must run inside a unit-of-work transaction.
    /// </summary>
    Task<bool> TryReserveStockAsync(string productId, int quantity, CancellationToken cancellationToken);

    /// <summary>Atomically returns reserved units to stock. Must run inside a unit-of-work transaction.</summary>
    Task ReleaseStockAsync(string productId, int quantity, CancellationToken cancellationToken);
}

public interface IUnitOfWork
{
    /// <summary>
    /// Persists tracked changes (and the outbox messages of raised domain events).
    /// Throws <see cref="ConcurrencyConflictException"/> or <see cref="PersistenceConflictException"/>.
    /// </summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs <paramref name="work"/> in a database transaction. The transaction is committed only when
    /// the work returns a successful result; it is rolled back on failure results and on exceptions.
    /// </summary>
    Task<Result<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        CancellationToken cancellationToken);
}

/// <summary>The row was changed by someone else since it was read (optimistic concurrency).</summary>
public sealed class ConcurrencyConflictException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>The database rejected the change, typically because of a unique constraint.</summary>
public sealed class PersistenceConflictException(string message, Exception? innerException = null)
    : Exception(message, innerException);
