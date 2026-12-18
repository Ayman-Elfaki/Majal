using Majal.Common.Abstractions;
using static Majal.Common.Abstractions.Constants;

namespace Majal.Generators.Aggregates;

public sealed class AggregateTemplate(AggregateGenerator.AggregateModel data) : BaseTemplate
{
    // A sealed aggregate gets private members: a new protected member of a sealed type is a warning (CS0628).
    private string Access => data.Shape.IsSealed ? "private" : "protected";

    public override string TransformText()
    {
        Clear();
        var type = OpenPartialType(data.Shape, [$"{MajalNamespace}.IAggregate<{data.DomainEventType}>"],
            $"Provides domain events and optimistic concurrency for the <see cref=\"{data.Shape.NameWithTypeParameters.ToCref()}\"/> aggregate.");
        WriteLine($"private readonly {GenericsNamespace}.List<{data.DomainEventType}> _domainEvents = new();");
        WriteLine($"private {BoolType} _touched;");
        WriteLine("");
        WriteLine("/// <inheritdoc />");
        WriteLine($"public {UIntType} Version {{ get; private set; }}");
        WriteLine("");
        WriteLine("/// <inheritdoc />");
        WriteLine($"public {GenericsNamespace}.IReadOnlyCollection<{data.DomainEventType}> DomainEvents => _domainEvents;");
        WriteLine("");
        WriteLine("/// <inheritdoc />");
        WriteLine($"public {GenericsNamespace}.IReadOnlyList<{data.DomainEventType}> DequeueDomainEvents()");
        WriteLine("{");
        PushIndent();
        WriteLine($"if (_domainEvents.Count == 0) return {SystemNamespace}.Array.Empty<{data.DomainEventType}>();");
        WriteLine("");
        WriteLine("var events = _domainEvents.ToArray();");
        WriteLine("_domainEvents.Clear();");
        WriteLine("return events;");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine($"{BoolType} {MajalNamespace}.IAggregate.ConsumeTouched()");
        WriteLine("{");
        PushIndent();
        WriteLine("if (!_touched) return false;");
        WriteLine("");
        WriteLine("_touched = false;");
        WriteLine("return true;");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine($"void {MajalNamespace}.IAggregate.EnsureInvariants()");
        WriteLine("{");
        PushIndent();
        WriteLine("EnsureInvariants();");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine("/// <summary>");
        WriteLine("/// Checks the rules that must hold whenever the aggregate is saved, however it got there. Implement it as");
        WriteLine("/// <c>partial void EnsureInvariants()</c> and throw a <see cref=\"global::Majal.DomainException\"/> (or use");
        WriteLine("/// <see cref=\"global::Majal.Guard\"/>) when one is broken; the EF Core integration calls it for every added,");
        WriteLine("/// changed or touched aggregate before anything is written.");
        WriteLine("/// </summary>");
        WriteLine("partial void EnsureInvariants();");
        WriteLine("");
        WriteLine($"void {MajalNamespace}.IAggregate.IncrementVersion()");
        WriteLine("{");
        PushIndent();
        WriteLine("Version++;");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine("/// <summary>");
        WriteLine("/// Records that a child of the aggregate changed, so the root's <c>UpdatedAt</c> and <c>Version</c> change on");
        WriteLine("/// save even when none of its own columns did.");
        WriteLine("/// </summary>");
        WriteLine($"{Access} void Touch()");
        WriteLine("{");
        PushIndent();
        WriteLine("_touched = true;");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine("/// <summary>");
        WriteLine("/// Raises <paramref name=\"domainEvent\"/>. It is dispatched when the aggregate is saved.");
        WriteLine("/// </summary>");
        WriteLine($"{Access} void Raise({data.DomainEventType} domainEvent)");
        WriteLine("{");
        PushIndent();
        WriteLine("_domainEvents.Add(domainEvent);");
        PopIndent();
        WriteLine("}");
        type.Dispose();

        return ToString();
    }
}
