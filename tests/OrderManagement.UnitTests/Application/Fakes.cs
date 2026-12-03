using OrderManagement.Application.Abstractions;
using OrderManagement.Domain.Common;

namespace OrderManagement.UnitTests.Application;

/// <summary>Records whether the work committed; no database involved.</summary>
internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    public bool Committed { get; private set; }

    public bool RolledBack { get; private set; }

    public Exception? ThrowOnSave { get; set; }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        SaveChangesCalls++;
        return ThrowOnSave is null ? Task.CompletedTask : Task.FromException(ThrowOnSave);
    }

    public async Task<Result<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<Result<T>>> work,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await work(cancellationToken);
            Committed = result.IsSuccess;
            RolledBack = result.IsFailure;
            return result;
        }
        catch
        {
            RolledBack = true;
            throw;
        }
    }
}
