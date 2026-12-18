using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Majal;

/// <summary>Dispatches a domain event to matching <see cref="IDomainEventReaction{TEvent}"/> services without reflection.</summary>
public interface IMajalEventDispatcher
{
    /// <summary>Dispatches <paramref name="domainEvent"/> to matching reactions resolved from <paramref name="services"/>.</summary>
    Task DispatchAsync(
        IServiceProvider services,
        object? context,
        object domainEvent,
        ISet<(Type Reaction, Type Contract)> completed,
        CancellationToken cancellationToken = default);
}
