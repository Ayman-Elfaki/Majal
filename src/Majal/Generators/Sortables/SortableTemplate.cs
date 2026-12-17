using Majal.Common.Abstractions;

namespace Majal.Generators.Sortables;

public sealed class SortableTemplate(TypeShape shape) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        using (OpenPartialType(shape, ["global::Majal.ISortable"],
                   $"Provides sort order support for <see cref=\"{shape.NameWithTypeParameters.ToCref()}\"/>."))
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

        return ToString();
    }
}
