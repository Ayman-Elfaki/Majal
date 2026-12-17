using Majal.Common.Abstractions;

namespace Majal.Generators.Translatables;

public sealed class TranslatableTemplate(TranslatableGenerator.TranslatableModel data) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        using (OpenPartialType(data.Shape, [$"global::Majal.ITranslatable<{data.LocaleType}>"],
                   $"Provides locale-based filtering support for <see cref=\"{data.Shape.NameWithTypeParameters.ToCref()}\"/>."))
        {
            WriteLines($$"""
                /// <inheritdoc />
                public required {{data.LocaleType}} Locale { get; set; }
                """);
        }

        return ToString();
    }
}
