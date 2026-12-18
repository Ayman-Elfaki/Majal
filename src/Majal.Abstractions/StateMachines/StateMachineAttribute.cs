using System;

namespace Majal;

/// <summary>
/// Turns a status enum into a state machine. Majal generates a <c>&lt;Enum&gt;Transitions</c> class with
/// <c>CanTransitionTo</c>, <c>TransitionTo</c> (which throws a <see cref="DomainException"/> with code
/// <c>invalid_&lt;enum&gt;_transition</c>), <c>NextStates</c> and <c>IsFinal</c> extension methods, from the
/// <see cref="TransitionsToAttribute"/>s on the members.
/// </summary>
[AttributeUsage(AttributeTargets.Enum, Inherited = false)]
public sealed class StateMachineAttribute : Attribute;

/// <summary>
/// Lists the states a <see cref="StateMachineAttribute"/> enum member may move to. A member without it is final.
/// </summary>
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public sealed class TransitionsToAttribute : Attribute
{
    /// <summary>Creates the attribute.</summary>
    /// <param name="states">Members of the same enum.</param>
    public TransitionsToAttribute(params object[] states)
    {
        States = states;
    }

    /// <summary>Gets the states the member may move to.</summary>
    public object[] States { get; }
}
