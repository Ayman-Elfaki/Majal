# State Machines Guide

Most aggregates have a status that may only move along certain paths: an order goes from open to paid or canceled, but
never from canceled back to paid. Majal turns the allowed moves, written once on the status enum, into the checks every
command needs.

## Usage

Mark the enum with `[StateMachine]` and list, on each member, the states it may move to with `[TransitionsTo]`. A
member without `[TransitionsTo]` is final.

```csharp
[StateMachine]
public enum OrderStatus
{
    [TransitionsTo(OrderStatus.Paid, OrderStatus.Canceled)]
    Open,

    [TransitionsTo(OrderStatus.Canceled, OrderStatus.Refunded)]
    Paid,

    Canceled,
    Refunded,
}
```

Majal generates `OrderStatusTransitions`, a static class of extension methods:

| Member | Does |
| --- | --- |
| `status.CanTransitionTo(target)` | Whether the move is declared. |
| `status.TransitionTo(target)` | Returns `target` when the move is declared, or when the status is already `target` (so repeating a command is harmless). Otherwise throws a `DomainException`. |
| `status.TryTransitionTo(target)` | Non-throwing variant returning `Outcome<TEnum>` (`target` or a `DomainError` with `InvalidTransitionCode` and `Details`). |
| `status.EnsureCanTransitionTo(target)` | Throws like `TransitionTo`, for checking before doing a command's work. |
| `status.NextStates()` | The states it may move to, in declaration order. |
| `status.IsFinal()` | Whether no transition leaves it. |
| `OrderStatusTransitions.InvalidTransitionCode` | The error code: `invalid_order_status_transition`. |

Use them inside the aggregate:

```csharp
[Entity, Aggregate]
public sealed partial class Order
{
    public OrderStatus Status { get; private set; }

    public void MarkPaid() => Status = Status.TransitionTo(OrderStatus.Paid);

    public void Cancel() => Status = Status.TransitionTo(OrderStatus.Canceled);
}
```

An invalid move throws `DomainException` with message `OrderStatus cannot change from Canceled to Paid.`, the code
above, and `Details` holding `From` and `To`, so the front end can explain it. See the
[Domain Errors Guide](errors.md).

Rules that depend on more than the status (an invoice that can't change once it was sent to the accounting system, for
example) stay in the aggregate, next to the generated check.

## Diagnostics

| Id | Severity | When |
| --- | --- | --- |
| `MJ011` | Error | A `[TransitionsTo]` argument isn't a member of the same enum. |
| `MJ012` | Warning | An enum has `[TransitionsTo]` members but no `[StateMachine]`, so nothing is generated. |

A nested enum gets its container's name as a prefix (`Order.Stage` generates `OrderStageTransitions`), and the class is
`internal` unless the enum and every type around it are public.
