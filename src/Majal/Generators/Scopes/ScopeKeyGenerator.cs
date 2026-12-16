using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Generators.Scopes;

/// <summary>Implements <c>IScoped&lt;TKey&gt;</c> on the type that declares a <c>[ScopeKey]</c> property.</summary>
[Generator]
public sealed class ScopeKeyGenerator : IIncrementalGenerator
{
    public readonly record struct ScopeKeyModel(TypeShape Shape, string PropertyName, string KeyType);

    public const string AttributeFullName = KnownAttributes.ScopeKey;

    public static readonly Feature<ScopeKeyModel, bool, ScopeKeyModel> Feature = new()
    {
        Attributes = [KnownAttributes.ScopeKey],
        Suffix = "ScopeKey",
        Predicate = static (node, _) => node is PropertyDeclarationSyntax,
        Extract = Extract,
        Options = static _ => true,
        Resolve = static (model, _) => model,
        // One file per key property: a type can only have one, but a hint per property keeps a mistake from crashing.
        Shape = static model => model.Shape with { HintName = $"{model.Shape.HintName}.{model.PropertyName}" },
        Render = static model => new ScopeKeyTemplate(model).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);

    private static Extracted<ScopeKeyModel> Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not IPropertySymbol { IsStatic: false } property) return Extracted<ScopeKeyModel>.Skip;
        if (property.ContainingType is not { } type) return Extracted<ScopeKeyModel>.Skip;

        if (PartialDeclarations.FindNonPartial(type, ct) is { } nonPartial)
        {
            return Extracted<ScopeKeyModel>.Report(DiagnosticInfo.Create(
                MajalDiagnostics.TypeMustBePartial, nonPartial, nonPartial.Name, "ScopeKey"));
        }

        return new ScopeKeyModel(TypeShape.From(type), property.Name, property.Type.ToFullyQualifiedName());
    }
}

public sealed class ScopeKeyTemplate(ScopeKeyGenerator.ScopeKeyModel data) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        var contract = $"global::Majal.IScoped<{data.KeyType}>";
        using (OpenPartialType(data.Shape, [contract],
                   $"Scopes <see cref=\"{data.Shape.NameWithTypeParameters.ToCref()}\"/> by <see cref=\"{data.PropertyName}\"/>."))
        {
            WriteLine($"{data.KeyType} {contract}.ScopeKey => {data.PropertyName};");
        }

        return ToString();
    }
}
