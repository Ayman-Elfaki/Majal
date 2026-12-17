using Majal.Common.Abstractions;
using static Majal.Common.Abstractions.Constants;

namespace Majal.Generators.Timelines;

public sealed class TimelineTemplate(TypeShape shape) : BaseTemplate
{
    public override string TransformText()
    {
        const string entry = $"{MajalNamespace}.TimelineEntry";

        Clear();
        using (OpenPartialType(shape, [$"{MajalNamespace}.ITimelined"],
                   $"Provides the append-only lifecycle timeline of <see cref=\"{shape.NameWithTypeParameters.ToCref()}\"/>."))
        {
        WriteLine("/// <inheritdoc />");
        WriteLine($"public {GenericsNamespace}.IReadOnlyList<{entry}> Timeline {{ get; private set; }} = {SystemNamespace}.Array.Empty<{entry}>();");
        WriteLine("");
        WriteLine("/// <summary>Appends a step to <see cref=\"Timeline\"/>.</summary>");
        WriteLine("/// <param name=\"at\">When the step happened.</param>");
        WriteLine("/// <param name=\"event\">What happened, as a stable name such as <c>confirmed</c>.</param>");
        WriteLine("/// <param name=\"note\">An optional free-text note, such as a cancellation reason.</param>");
        WriteLine("/// <param name=\"actor\">An optional name of who did it.</param>");
        WriteLine($"{(shape.IsSealed ? "private" : "protected")} void Log({SystemNamespace}.DateTimeOffset at, {StringType} @event, {StringType}? note = null, {StringType}? actor = null)");
        WriteLine("{");
        PushIndent();
        WriteLine("// A new list rather than an in-place append, so that EF Core sees the property change.");
        WriteLine($"var timeline = new {GenericsNamespace}.List<{entry}>(Timeline.Count + 1);");
        WriteLine("timeline.AddRange(Timeline);");
        WriteLine($"timeline.Add(new {entry}(at, @event, note, actor));");
        WriteLine("Timeline = timeline.AsReadOnly();");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine("/// <summary>Appends a step done by <paramref name=\"actor\"/> to <see cref=\"Timeline\"/>, keeping their id beside their name.</summary>");
        WriteLine("/// <param name=\"at\">When the step happened.</param>");
        WriteLine("/// <param name=\"event\">What happened, as a stable name such as <c>confirmed</c>.</param>");
        WriteLine("/// <param name=\"actor\">Who did it.</param>");
        WriteLine("/// <param name=\"note\">An optional free-text note, such as a cancellation reason.</param>");
        WriteLine($"{(shape.IsSealed ? "private" : "protected")} void Log<TActorId>({SystemNamespace}.DateTimeOffset at, {StringType} @event, {MajalNamespace}.Actor<TActorId> actor, {StringType}? note = null)");
        WriteLine($"    where TActorId : struct, {SystemNamespace}.IEquatable<TActorId>");
        WriteLine("{");
        PushIndent();
        WriteLine($"var timeline = new {GenericsNamespace}.List<{entry}>(Timeline.Count + 1);");
        WriteLine("timeline.AddRange(Timeline);");
        WriteLine($"timeline.Add({entry}.By(at, @event, actor, note));");
        WriteLine("Timeline = timeline.AsReadOnly();");
        PopIndent();
        WriteLine("}");
        }

        return ToString();
    }
}
