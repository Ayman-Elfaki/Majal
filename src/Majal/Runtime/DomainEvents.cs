using System.ComponentModel;

namespace Majal;

/// <summary>
/// The events that the aggregates of this unit of work raised. Repositories add to it; the pipeline runs the reactions to
/// each and then hands it to the outbox.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DomainEvents
{
    private readonly List<IDomainEvent> _raised = [];
    private int _taken;

    /// <summary>Everything that was raised so far, also what is followed up already.</summary>
    public IReadOnlyList<IDomainEvent> Raised => _raised;

    public void Add(IDomainEvent domainEvent) => _raised.Add(domainEvent);

    internal bool TryTake([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IDomainEvent? domainEvent)
    {
        domainEvent = _taken < _raised.Count ? _raised[_taken++] : null;
        return domainEvent is not null;
    }
}
