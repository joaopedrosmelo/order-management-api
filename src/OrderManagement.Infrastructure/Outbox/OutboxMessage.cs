namespace OrderManagement.Infrastructure.Outbox;

/// <summary>
/// A domain event stored in the same transaction as the state change that raised it
/// (transactional outbox). A background processor dispatches it afterwards, so an event is never
/// lost when the process crashes after commit and never published for a rolled-back change.
/// </summary>
public sealed class OutboxMessage
{
    public const int MaxErrorLength = 2000;

    public Guid Id { get; init; }

    /// <summary>Event type name, used to deserialize <see cref="Content"/>.</summary>
    public required string Type { get; init; }

    /// <summary>Event payload as JSON.</summary>
    public required string Content { get; init; }

    public DateTime OccurredAt { get; init; }

    public DateTime? ProcessedAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }
}

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Runs the background processor. Disabled in tests that drive the processor manually.</summary>
    public bool Enabled { get; set; } = true;

    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(5);

    public int BatchSize { get; set; } = 20;

    /// <summary>After this many failed attempts a message is left for manual inspection (dead letter).</summary>
    public int MaxAttempts { get; set; } = 5;
}
