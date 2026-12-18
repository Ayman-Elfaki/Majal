using Majal.Common.Abstractions;
using static Majal.Common.Abstractions.Constants;

namespace Majal.Generators.Domain;

public sealed class DomainEntityTemplate(DomainEntityGenerator.DomainEntityModel data) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();

        var self = data.Shape.NameWithTypeParameters;
        var cref = self.ToCref();
        var restricted = data.Shape.IsSealed ? "private" : "protected";

        var interfaces = new List<string>();
        if (data.Entity is { } entity)
        {
            interfaces.Add($"global::Majal.IEntity<{entity.IdType}>");
            interfaces.Add($"global::System.IEquatable<{self}>");
            interfaces.Add("global::System.IComparable");
            interfaces.Add($"global::System.IComparable<{self}>");
        }

        if (data.Aggregate is { } aggregate)
            interfaces.Add($"{MajalNamespace}.IAggregate<{aggregate.DomainEventType}>");
        if (data.IsAuditable)
            interfaces.Add("global::Majal.IAuditable");
        if (data.IsSoftDeletable)
            interfaces.Add("global::Majal.ISoftDeletable");
        if (data.IsSortable)
            interfaces.Add("global::Majal.ISortable");
        if (data.IsTimeline)
            interfaces.Add($"{MajalNamespace}.ITimelined");
        if (data.Translatable is { } translatable)
            interfaces.Add($"global::Majal.ITranslatable<{translatable.LocaleType}>");

        var summary = data.Entity is null && data.DerivedForeignKeys.Count > 0 && interfaces.Count == 0
            ? $"Provides foreign keys for <see cref=\"{cref}\"/>."
            : $"Provides Majal domain infrastructure for <see cref=\"{cref}\"/>.";

        using (OpenPartialType(data.Shape, interfaces, summary))
        {
            var wroteSection = false;

            if (data.Entity is { } e)
            {
                WriteEntity(e, self, cref, restricted);
                wroteSection = true;
            }
            else if (data.DerivedForeignKeys.Count > 0)
            {
                WriteForeignKeys(data.DerivedForeignKeys);
                wroteSection = true;
            }

            if (data.Aggregate is { } a)
            {
                if (wroteSection) WriteLine("");
                WriteAggregate(a, restricted);
                wroteSection = true;
            }

            if (data.IsAuditable)
            {
                if (wroteSection) WriteLine("");
                WriteAuditable();
                wroteSection = true;
            }

            if (data.IsSoftDeletable)
            {
                if (wroteSection) WriteLine("");
                WriteSoftDeletable();
                wroteSection = true;
            }

            if (data.IsSortable)
            {
                if (wroteSection) WriteLine("");
                WriteSortable();
                wroteSection = true;
            }

            if (data.IsTimeline)
            {
                if (wroteSection) WriteLine("");
                WriteTimeline(restricted);
                wroteSection = true;
            }

            if (data.Translatable is { } t)
            {
                if (wroteSection) WriteLine("");
                WriteTranslatable(t);
            }
        }

        return ToString();
    }

    private void WriteEntity(
        DomainEntityGenerator.EntityTraitModel entity,
        string self,
        string cref,
        string restricted)
    {
        if (entity.EmitConstructor)
        {
            WriteLines($$"""
                /// <summary>
                /// Initializes a new instance of <see cref="{{cref}}"/>.
                /// </summary>
                {{restricted}} {{data.Shape.Name}}()
                {
                }
                """);
        }

        if (entity.EmitId)
        {
            WriteLines($$"""
                /// <inheritdoc />
                public {{entity.IdType}} Id { get; {{restricted}} init; } = {{entity.IdInitializer ?? "default!"}};
                """);
        }

        WriteForeignKeys(entity.ForeignKeys);

        var typeCheck = data.Shape.IsSealed
            ? string.Empty
            : "\n                if (other.GetType() != GetType()) return false;";

        WriteLines($$"""

            /// <inheritdoc />
            public bool Equals({{self}}? other)
            {
                if (other is null) return false;
                if (ReferenceEquals(this, other)) return true;{{typeCheck}}
                if (IsTransient() || other.IsTransient()) return false;
                return global::System.Collections.Generic.EqualityComparer<{{entity.IdType}}>.Default.Equals(Id, other.Id);
            }

            /// <inheritdoc />
            public override bool Equals(object? obj) => obj is {{self}} other && Equals(other);

            /// <summary>Determines whether this entity is transient (not yet persisted to the data store).</summary>
            private bool IsTransient()
            {
                return global::System.Collections.Generic.EqualityComparer<{{entity.IdType}}>.Default.Equals(Id, default!);
            }

            /// <inheritdoc />
            public static bool operator ==({{self}}? a, {{self}}? b)
            {
                if (a is null && b is null) return true;
                if (a is null || b is null) return false;
                return a.Equals(b);
            }

            /// <inheritdoc />
            public static bool operator !=({{self}}? a, {{self}}? b) => !(a == b);

            /// <inheritdoc />
            public override int GetHashCode() => global::System.HashCode.Combine(GetType(), Id);

            /// <inheritdoc />
            public int CompareTo({{self}}? other)
            {
                if (other is null) return 1;
                if (ReferenceEquals(this, other)) return 0;
                return global::System.Collections.Generic.Comparer<{{entity.IdType}}>.Default.Compare(Id, other.Id);
            }

            /// <inheritdoc />
            public int CompareTo(object? other)
            {
                if (other is null) return 1;
                if (other is {{self}} entity) return CompareTo(entity);
                throw new global::System.ArgumentException($"Object must be of type {nameof({{self}})}.", nameof(other));
            }

            /// <inheritdoc />
            public static bool operator <({{self}}? a, {{self}}? b) => a is null ? b is not null : a.CompareTo(b) < 0;

            /// <inheritdoc />
            public static bool operator <=({{self}}? a, {{self}}? b) => a is null || a.CompareTo(b) <= 0;

            /// <inheritdoc />
            public static bool operator >({{self}}? a, {{self}}? b) => a is not null && a.CompareTo(b) > 0;

            /// <inheritdoc />
            public static bool operator >=({{self}}? a, {{self}}? b) => a is null ? b is null : a.CompareTo(b) >= 0;
            """);
    }

    private void WriteForeignKeys(IEnumerable<DomainEntityGenerator.ForeignKeyData> foreignKeys)
    {
        foreach (var fk in foreignKeys)
        {
            var initializer = !fk.IsNullable && !fk.IsValueType ? " = default!;" : string.Empty;
            WriteLines($$"""

                /// <summary>
                /// Gets or sets the foreign key for <see cref="{{fk.NavigationPropertyName}}"/>.
                /// </summary>
                public {{fk.Type}} {{fk.Name}} { get; set; }{{initializer}}
                """);
        }
    }

    private void WriteAggregate(DomainEntityGenerator.AggregateTraitModel aggregate, string restricted)
    {
        WriteLine($"private readonly {GenericsNamespace}.List<{aggregate.DomainEventType}> _domainEvents = new();");
        WriteLine($"private {BoolType} _touched;");
        WriteLine("");
        WriteLine("/// <inheritdoc />");
        WriteLine($"public {UIntType} Version {{ get; private set; }}");
        WriteLine("");
        WriteLine("/// <inheritdoc />");
        WriteLine($"public {GenericsNamespace}.IReadOnlyCollection<{aggregate.DomainEventType}> DomainEvents => _domainEvents;");
        WriteLine("");
        WriteLine("/// <inheritdoc />");
        WriteLine($"public {GenericsNamespace}.IReadOnlyList<{aggregate.DomainEventType}> DequeueDomainEvents()");
        WriteLine("{");
        PushIndent();
        WriteLine($"if (_domainEvents.Count == 0) return {SystemNamespace}.Array.Empty<{aggregate.DomainEventType}>();");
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
        WriteLine($"{GenericsNamespace}.IEnumerable<object> {MajalNamespace}.IAggregate.GetDomainEvents()");
        WriteLine("{");
        PushIndent();
        WriteLine("foreach (var domainEvent in _domainEvents) yield return domainEvent;");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine("/// <summary>");
        WriteLine("/// Records that a child of the aggregate changed, so the root's <c>UpdatedAt</c> and <c>Version</c> change on");
        WriteLine("/// save even when none of its own columns did.");
        WriteLine("/// </summary>");
        WriteLine($"{restricted} void Touch()");
        WriteLine("{");
        PushIndent();
        WriteLine("_touched = true;");
        PopIndent();
        WriteLine("}");
        WriteLine("");
        WriteLine("/// <summary>");
        WriteLine("/// Raises <paramref name=\"domainEvent\"/>. It is dispatched when the aggregate is saved.");
        WriteLine("/// </summary>");
        WriteLine($"{restricted} void Raise({aggregate.DomainEventType} domainEvent)");
        WriteLine("{");
        PushIndent();
        WriteLine("_domainEvents.Add(domainEvent);");
        PopIndent();
        WriteLine("}");
    }

    private void WriteAuditable()
    {
        WriteLines("""
            /// <inheritdoc />
            public global::System.DateTimeOffset CreatedAt { get; private set; }

            /// <inheritdoc />
            public global::System.DateTimeOffset UpdatedAt { get; private set; }

            void global::Majal.IAuditable.StampCreated(global::System.DateTimeOffset now)
            {
                CreatedAt = now;
                UpdatedAt = now;
            }

            void global::Majal.IAuditable.StampUpdated(global::System.DateTimeOffset now)
            {
                UpdatedAt = now;
            }
            """);
    }

    private void WriteSoftDeletable()
    {
        WriteLines("""
            /// <inheritdoc />
            public global::System.DateTimeOffset? DeletedAt { get; private set; }

            /// <summary>Gets whether the entity is deleted.</summary>
            public bool IsDeleted => DeletedAt is not null;

            /// <inheritdoc />
            public void Delete(global::System.DateTimeOffset now)
            {
                DeletedAt ??= now;
            }

            /// <inheritdoc />
            public void Restore()
            {
                DeletedAt = null;
            }
            """);
    }

    private void WriteSortable()
    {
        WriteLines("""
            /// <inheritdoc />
            public int SortOrder { get; private set; }

            /// <inheritdoc />
            public void MoveTo(int sortOrder)
            {
                if (sortOrder < 0) throw new global::Majal.DomainException("The sort order cannot be negative.", "negative");
                SortOrder = sortOrder;
            }
            """);
    }

    private void WriteTimeline(string restricted)
    {
        const string entry = $"{MajalNamespace}.TimelineEntry";

        WriteLine("/// <inheritdoc />");
        WriteLine($"public {GenericsNamespace}.IReadOnlyList<{entry}> Timeline {{ get; private set; }} = {SystemNamespace}.Array.Empty<{entry}>();");
        WriteLine("");
        WriteLine("/// <summary>Appends a step to <see cref=\"Timeline\"/>.</summary>");
        WriteLine("/// <param name=\"at\">When the step happened.</param>");
        WriteLine("/// <param name=\"event\">What happened, as a stable name such as <c>confirmed</c>.</param>");
        WriteLine("/// <param name=\"note\">An optional free-text note, such as a cancellation reason.</param>");
        WriteLine("/// <param name=\"actor\">An optional name of who did it.</param>");
        WriteLine($"{restricted} void Log({SystemNamespace}.DateTimeOffset at, {StringType} @event, {StringType}? note = null, {StringType}? actor = null)");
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
        WriteLine($"{restricted} void Log({SystemNamespace}.DateTimeOffset at, {StringType} @event, {MajalNamespace}.Actor actor, {StringType}? note = null)");
        WriteLine("{");
        PushIndent();
        WriteLine($"var timeline = new {GenericsNamespace}.List<{entry}>(Timeline.Count + 1);");
        WriteLine("timeline.AddRange(Timeline);");
        WriteLine($"timeline.Add({entry}.By(at, @event, actor, note));");
        WriteLine("Timeline = timeline.AsReadOnly();");
        PopIndent();
        WriteLine("}");
    }

    private void WriteTranslatable(DomainEntityGenerator.TranslatableTraitModel translatable)
    {
        WriteLines($$"""
            /// <inheritdoc />
            public required {{translatable.LocaleType}} Locale { get; set; }
            """);
    }
}
