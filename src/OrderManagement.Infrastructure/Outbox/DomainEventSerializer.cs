using System.Collections.Frozen;
using System.Text.Json;
using OrderManagement.Domain.Common;

namespace OrderManagement.Infrastructure.Outbox;

/// <summary>
/// Serializes domain events for the outbox. Only event types from the Domain assembly can be
/// deserialized: the stored type name is never used to load arbitrary types.
/// </summary>
public static class DomainEventSerializer
{
    private static readonly FrozenDictionary<string, Type> EventTypes = typeof(IDomainEvent).Assembly
        .GetTypes()
        .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IDomainEvent).IsAssignableFrom(t))
        .ToFrozenDictionary(t => t.Name, StringComparer.Ordinal);

    public static OutboxMessage ToOutboxMessage(IDomainEvent domainEvent, DateTime occurredAt) => new()
    {
        Id = Guid.CreateVersion7(),
        Type = domainEvent.GetType().Name,
        Content = JsonSerializer.Serialize(domainEvent, domainEvent.GetType()),
        OccurredAt = occurredAt,
    };

    public static IDomainEvent Deserialize(OutboxMessage message)
    {
        if (!EventTypes.TryGetValue(message.Type, out var type))
        {
            throw new InvalidOperationException($"Unknown domain event type '{message.Type}'.");
        }

        return (IDomainEvent)(JsonSerializer.Deserialize(message.Content, type)
            ?? throw new InvalidOperationException($"Outbox message {message.Id} has an empty payload."));
    }
}
