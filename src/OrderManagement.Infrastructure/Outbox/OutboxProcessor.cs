using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderManagement.Application.Abstractions;
using OrderManagement.Domain.Common;
using OrderManagement.Infrastructure.Persistence;

namespace OrderManagement.Infrastructure.Outbox;

/// <summary>
/// Dispatches pending outbox messages to their <see cref="IDomainEventHandler{TEvent}"/>s.
/// The changes made by the handlers and the "processed" mark are saved in one transaction, so a
/// message is either fully handled or retried later (at-least-once delivery).
/// </summary>
public sealed class OutboxProcessor(
    OrderManagementDbContext dbContext,
    IServiceProvider serviceProvider,
    TimeProvider clock,
    IOptions<OutboxOptions> options,
    ILogger<OutboxProcessor> logger)
{
    private static readonly MethodInfo DispatchMethod =
        typeof(OutboxProcessor).GetMethod(nameof(DispatchAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <returns>The number of messages processed successfully.</returns>
    public async Task<int> ProcessPendingAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var ids = await dbContext.OutboxMessages
            .AsNoTracking()
            .Where(m => m.ProcessedAt == null && m.Attempts < settings.MaxAttempts)
            .OrderBy(m => m.OccurredAt)
            .Select(m => m.Id)
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        var processed = 0;
        foreach (var id in ids)
        {
            if (await ProcessAsync(id, cancellationToken))
            {
                processed++;
            }
        }

        return processed;
    }

    private async Task<bool> ProcessAsync(Guid id, CancellationToken cancellationToken)
    {
        dbContext.ChangeTracker.Clear();
        var message = await dbContext.OutboxMessages.SingleOrDefaultAsync(
            m => m.Id == id && m.ProcessedAt == null,
            cancellationToken);
        if (message is null)
        {
            return false; // Processed by another instance in the meantime.
        }

        try
        {
            var domainEvent = DomainEventSerializer.Deserialize(message);
            await (Task)DispatchMethod.MakeGenericMethod(domainEvent.GetType())
                .Invoke(this, [domainEvent, cancellationToken])!;

            message.ProcessedAt = clock.GetUtcNow().UtcDateTime;
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Failed to process outbox message {MessageId} ({Type})", message.Id, message.Type);

            dbContext.ChangeTracker.Clear();
            var error = ex.ToString();
            error = error.Length > OutboxMessage.MaxErrorLength ? error[..OutboxMessage.MaxErrorLength] : error;
            await dbContext.OutboxMessages
                .Where(m => m.Id == id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(m => m.Attempts, m => m.Attempts + 1).SetProperty(m => m.LastError, error),
                    cancellationToken);
            return false;
        }
    }

    private async Task DispatchAsync<TEvent>(TEvent domainEvent, CancellationToken cancellationToken)
        where TEvent : IDomainEvent
    {
        foreach (var handler in serviceProvider.GetServices<IDomainEventHandler<TEvent>>())
        {
            await handler.HandleAsync(domainEvent, cancellationToken);
        }
    }
}

/// <summary>Polls the outbox periodically. Each iteration uses its own DI scope (and DbContext).</summary>
public sealed class OutboxBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<OutboxOptions> options,
    ILogger<OutboxBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("Outbox processor is disabled");
            return;
        }

        using var timer = new PeriodicTimer(options.Value.PollingInterval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
                await processor.ProcessPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Outbox processing iteration failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
