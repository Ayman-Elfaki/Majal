using System.ComponentModel;

namespace Majal;

/// <summary>
/// The events that the aggregates of this unit of work raised. Repositories add to it; the pipeline runs the reactions to
/// each and then hands it to the outbox.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DomainEvents
{
    private readonly Queue<IDomainEvent> _raised = [];

    public void Add(IDomainEvent domainEvent) => _raised.Enqueue(domainEvent);

    internal bool TryTake([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IDomainEvent? domainEvent) => _raised.TryDequeue(out domainEvent);
}
