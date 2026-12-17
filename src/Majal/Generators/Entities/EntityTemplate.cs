using Majal.Common.Abstractions;

namespace Majal.Generators.Entities;

public abstract class EntityTemplateBase : BaseTemplate
{
    protected void WriteForeignKeys(IEnumerable<EntityGenerator.ForeignKeyData> foreignKeys)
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
}

/// <summary>Generates a partial for a class derived from an entity, containing only foreign keys.</summary>
public sealed class DerivedEntityTemplate(EntityGenerator.DerivedEntityModel data) : EntityTemplateBase
{
    public override string TransformText()
    {
        Clear();
        using (OpenPartialType(data.Shape, summary:
                   $"Provides foreign keys for <see cref=\"{data.Shape.NameWithTypeParameters.ToCref()}\"/>."))
        {
            WriteForeignKeys(data.ForeignKeys);
        }

        return ToString();
    }
}

public sealed class EntityTemplate(EntityGenerator.EntityModel data) : EntityTemplateBase
{
    public override string TransformText()
    {
        Clear();
        var self = data.Shape.NameWithTypeParameters;
        var cref = self.ToCref();
        var restricted = data.Shape.IsSealed ? "private" : "protected";

        using (OpenPartialType(data.Shape,
                   [$"global::Majal.IEntity<{data.IdType}>", "global::System.IComparable", $"global::System.IComparable<{self}>"],
                   $"Provides entity infrastructure for <see cref=\"{cref}\"/>."))
        {
            if (data.EmitConstructor)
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

            if (data.EmitId)
            {
                WriteLines($$"""
                    /// <inheritdoc />
                    public {{data.IdType}} Id { get; {{restricted}} init; } = {{data.IdInitializer ?? "default!"}};
                    """);
            }

            WriteForeignKeys(data.ForeignKeys);

            WriteLines($$"""

                /// <inheritdoc />
                public override bool Equals(object? obj)
                {
                    if (obj is not {{self}} other) return false;
                    if (ReferenceEquals(this, other)) return true;
                    if (other.GetType() != GetType()) return false;
                    if (IsTransient() || other.IsTransient()) return false;
                    return global::System.Collections.Generic.EqualityComparer<{{data.IdType}}>.Default.Equals(Id, other.Id);
                }

                /// <summary>Determines whether this entity is transient (not yet persisted to the data store).</summary>
                private bool IsTransient()
                {
                    return global::System.Collections.Generic.EqualityComparer<{{data.IdType}}>.Default.Equals(Id, default);
                }

                /// <inheritdoc />
                public static bool operator ==({{self}}? a, {{self}}? b)
                {
                    if (a is null && b is null) return true;
                    if (a is null || b is null) return false;
                    return a.Equals(b);
                }

                /// <inheritdoc />
                public static bool operator !=({{self}}? a, {{self}}? b)
                {
                    return !(a == b);
                }

                /// <inheritdoc />
                public override int GetHashCode()
                {
                    return (GetType(), Id).GetHashCode();
                }

                /// <inheritdoc />
                public int CompareTo({{self}}? other)
                {
                    if (other is null) return 1;
                    if (ReferenceEquals(this, other)) return 0;
                    return global::System.Collections.Generic.Comparer<{{data.IdType}}>.Default.Compare(Id, other.Id);
                }

                /// <inheritdoc />
                public int CompareTo(object? other)
                {
                    return CompareTo(other as {{self}});
                }
                """);
        }

        return ToString();
    }
}
