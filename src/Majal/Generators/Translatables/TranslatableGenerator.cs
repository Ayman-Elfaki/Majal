using System.Text;
using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Translatables;

/// <summary>
/// Implements <c>ITranslatable&lt;TLocale&gt;</c> on <c>[Translatable]</c> entities, and emits the locale helpers
/// configured by <c>[assembly: TranslatableOptions]</c>.
/// </summary>
[Generator]
public sealed class TranslatableGenerator : IIncrementalGenerator
{
    /// <param name="LocaleType">The locale type from <c>[Translatable&lt;TLocale&gt;]</c>; null to use the default.</param>
    public readonly record struct TranslatableFacts(TypeShape Shape, string? LocaleType);

    public readonly record struct TranslatableModel(TypeShape Shape, string LocaleType);

    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string AttributeName = nameof(TranslatableAttribute);

    public static readonly Feature<TranslatableFacts, string?, TranslatableModel> Feature = new()
    {
        Attributes = [KnownAttributes.Translatable, KnownAttributes.TranslatableOfT],
        Suffix = "Translatable",
        Predicate = FeaturePipeline.IsClass,
        Extract = Extract,
        Options = static o => o.Translatable.DefaultLocaleType,
        Resolve = static (facts, defaultLocale) =>
            new TranslatableModel(facts.Shape, facts.LocaleType ?? defaultLocale ?? "string"),
        Shape = static model => model.Shape,
        Render = static model => new TranslatableTemplate(model).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.Register(Feature);

        var optionsProvider = MajalOptions.Provider(context)
            .Select(static (o, _) => o.Translatable)
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Options);

        context.RegisterSourceOutput(optionsProvider, static (productionContext, options) =>
        {
            if (options.SupportedLocales is not { Count: > 0 } locales) return;

            var ns = !string.IsNullOrWhiteSpace(options.Namespace)
                ? options.Namespace!
                : AttributeNamespace;

            var template = new TranslatableExtensionsTemplate
            {
                Namespace = ns,
                Locales = [.. locales],
                LocaleType = options.DefaultLocaleType ?? "string",
                ExceptionType = options.ExceptionType,
                ExceptionHasStringConstructor = options.ExceptionHasStringConstructor
            };
            var code = template.TransformText();
            productionContext.AddSource("TranslatableExtensions.g.cs",
                SourceText.From(code, Encoding.UTF8));

            if (!options.GenerateLocalizedText) return;

            var localizedText = new LocalizedTextTemplate
            {
                Namespace = ns,
                Locales = [.. locales],
                ExceptionType = options.ExceptionType,
                ExceptionHasStringConstructor = options.ExceptionHasStringConstructor
            };
            productionContext.AddSource("LocalizedText.g.cs",
                SourceText.From(localizedText.TransformText(), Encoding.UTF8));
        });
    }

    private static Extracted<TranslatableFacts> Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        var shape = Targets.CheckEntityTrait(context, "Translatable", ct);
        if (shape.Model is not { } s) return shape.Select(_ => default(TranslatableFacts));

        var localeType = DomainTraitReader.TypeArgument(context.Attributes.FirstOrDefault());
        return new TranslatableFacts(s, localeType?.ToFullyQualifiedName());
    }
}
