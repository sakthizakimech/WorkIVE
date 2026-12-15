namespace HCM.Domain.Common;

public interface IDomainEvent
{
    Guid EventId { get; }
    DateTime OccurredOn { get; }
}

public abstract record DomainEvent : IDomainEvent
{
    public Guid EventId { get; init; } = Guid.CreateVersion7();
    public DateTime OccurredOn { get; init; } = DateTime.UtcNow;
}

/// <summary>Events implementing this interface are also written to the transactional outbox for cross-module consumers.</summary>
public interface IIntegrationEvent : IDomainEvent;
