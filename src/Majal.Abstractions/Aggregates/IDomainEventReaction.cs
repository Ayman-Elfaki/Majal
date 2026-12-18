using System.Threading;
using System.Threading.Tasks;

namespace Majal;

/// <summary>
/// Reacts to a domain event inside the save that raised it, before the changes are written: for a follow-up in the
/// same database that the caller must see at once, such as reserving stock when an order is placed. The reaction's own
/// changes are saved together with the command's, and a failure aborts the whole save.
/// </summary>
/// <remarks>
/// <para>
/// With EF Core, register reactions as scoped services. Majal resolves them from the application service provider
/// that created the context (as <c>AddDbContext</c> sets up), so a reaction can take the same context as a dependency.
/// Reactions to events they raise themselves run in the same save, up to a fixed number of rounds.
/// </para>
/// <para>
/// The events stay on the aggregate, so work that calls another service, fans out or must not hold up the command can
/// still dequeue and publish them after the commit.
/// </para>
/// </remarks>
/// <typeparam name="TEvent">The event type reacted to. Reactions are matched on the event's exact runtime type.</typeparam>
public interface IDomainEventReaction<in TEvent>
{
    /// <summary>Applies the reaction to <paramref name="domainEvent"/>.</summary>
    Task ReactAsync(TEvent domainEvent, CancellationToken cancellationToken);
}

/// <summary>
/// Reacts to a domain event inside the save that raised it, and is handed the context that is being saved. Prefer it
/// to <see cref="IDomainEventReaction{TEvent}"/> whenever the reaction changes data: it can't end up changing another
/// instance of the context, which happens when the context isn't the one the service scope holds (a context created
/// with <see langword="new"/>, from a pooled factory, or by a framework such as Wolverine).
/// </summary>
/// <remarks>
/// Register it as a scoped service, as for <see cref="IDomainEventReaction{TEvent}"/>. Majal runs the reactions
/// registered for the saving context's own type and for each of its base types.
/// </remarks>
/// <typeparam name="TEvent">The event type reacted to. Reactions are matched on the event's exact runtime type.</typeparam>
/// <typeparam name="TContext">The context type, such as your <c>AppDbContext</c>.</typeparam>
public interface IDomainEventReaction<in TEvent, in TContext>
{
    /// <summary>Applies the reaction to <paramref name="domainEvent"/>, changing <paramref name="context"/>.</summary>
    Task ReactAsync(TEvent domainEvent, TContext context, CancellationToken cancellationToken);
}
