using Majal.Common.Abstractions;

namespace Majal.Generators.Auditables;

public sealed class AuditableTemplate(TypeShape shape) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        using (OpenPartialType(shape, ["global::Majal.IAuditable"],
                   $"Provides auditing timestamps for <see cref=\"{shape.NameWithTypeParameters.ToCref()}\"/>."))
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

        return ToString();
    }
}
