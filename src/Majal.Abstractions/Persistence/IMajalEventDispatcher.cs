using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Majal;

/// <summary>Dispatches a domain event to matching <see cref="IDomainEventReaction{TEvent}"/> services without reflection.</summary>
public interface IMajalEventDispatcher
{
    /// <summary>Gets the domain event type this dispatcher handles.</summary>
    Type EventType { get; }

    /// <summary>Dispatches <paramref name="domainEvent"/> to matching reactions resolved from <paramref name="services"/>.</summary>
    Task DispatchAsync(
        IServiceProvider services,
        object? context,
        object domainEvent,
        ISet<(Type Reaction, Type Contract)> completed,
        CancellationToken cancellationToken = default);
}
