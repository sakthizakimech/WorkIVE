using HCM.Domain.Common;
using MediatR;

namespace HCM.Application.Common.Abstractions;

/// <summary>MediatR envelope for domain events so the domain stays free of MediatR.</summary>
public sealed record DomainEventNotification<TEvent>(TEvent Event) : INotification where TEvent : IDomainEvent;
