using Majal.Common.Abstractions;

namespace Majal.Generators.SoftDeletables;

public sealed class SoftDeletableTemplate(TypeShape shape) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        using (OpenPartialType(shape, ["global::Majal.ISoftDeletable"],
                   $"Provides soft deletion for <see cref=\"{shape.NameWithTypeParameters.ToCref()}\"/>."))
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

        return ToString();
    }
}
