using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Generators.Collections;

/// <summary>One <see cref="EncapsulatedAttribute"/> property to implement over a generated private collection.</summary>
public readonly record struct EncapsulatedModel(
    TypeShape Shape,
    string Modifiers,
    string PropertyType,
    string PropertyName,
    string FieldType,
    string FieldName);

/// <summary>Implements <see cref="EncapsulatedAttribute"/> properties over a generated private collection.</summary>
[Generator]
public sealed class EncapsulatedGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string AttributeName = nameof(EncapsulatedAttribute);

    private const string Generic = "global::System.Collections.Generic";

    public static readonly Feature<EncapsulatedModel, bool, EncapsulatedModel> Feature = new()
    {
        Attributes = [$"{AttributeNamespace}.{AttributeName}"],
        Suffix = "Encapsulated",
        Predicate = static (node, _) => node is PropertyDeclarationSyntax,
        Extract = Extract,
        Options = static _ => true,
        Resolve = static (model, _) => model,
        Shape = static model => model.Shape with { HintName = $"{model.Shape.HintName}.{model.PropertyName}" },
        Render = static model => new EncapsulatedTemplate(model).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);

    private static Extracted<EncapsulatedModel> Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not IPropertySymbol property ||
            context.TargetNode is not PropertyDeclarationSyntax declaration ||
            property.ContainingType is not { } owner)
            return Extracted<EncapsulatedModel>.Skip;

        var shapeProblem = DiagnosticInfo.Create(MajalDiagnostics.EncapsulatedShape, property, property.Name);
        var accessors = declaration.AccessorList?.Accessors;
        var getOnly = accessors is { Count: 1 } list &&
                      list[0] is { Body: null, ExpressionBody: null } accessor &&
                      accessor.IsKind(SyntaxKind.GetAccessorDeclaration);
        if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword) || property.IsStatic || !getOnly ||
            declaration.Initializer is not null || declaration.ExpressionBody is not null)
            return Extracted<EncapsulatedModel>.Report(shapeProblem);

        if (BackingType(property.Type) is not { } fieldType) return Extracted<EncapsulatedModel>.Report(shapeProblem);

        if (PartialDeclarations.FindNonPartial(owner, ct) is { } nonPartial)
            return Extracted<EncapsulatedModel>.Report(
                DiagnosticInfo.Create(MajalDiagnostics.TypeMustBePartial, nonPartial, nonPartial.Name, "Encapsulated"));

        return new EncapsulatedModel(
            TypeShape.From(owner),
            string.Join(" ", declaration.Modifiers.Select(m => m.ValueText)),
            property.Type.ToFullyQualifiedName(),
            property.Name,
            fieldType,
            FieldName(property.Name));
    }

    private static string? BackingType(ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named) return null;

        var element = named.TypeArguments[0].ToFullyQualifiedName();
        return named.OriginalDefinition.ToDisplayString() switch
        {
            "System.Collections.Generic.IReadOnlyList<T>" or "System.Collections.Generic.IReadOnlyCollection<T>"
                or "System.Collections.Generic.IEnumerable<T>" => $"{Generic}.List<{element}>",
            "System.Collections.Generic.IReadOnlySet<T>" => $"{Generic}.HashSet<{element}>",
            _ => null
        };
    }

    private static string FieldName(string propertyName) =>
        "_" + char.ToLowerInvariant(propertyName[0]) + propertyName.Substring(1);
}

public sealed class EncapsulatedTemplate(EncapsulatedModel model) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        using (OpenPartialType(model.Shape))
        {
            WriteLines($$"""
                /// <summary>The items of <see cref="{{model.PropertyName}}"/>; only this type changes them.</summary>
                private {{model.FieldType}} {{model.FieldName}} = new();

                {{model.Modifiers}} {{model.PropertyType}} {{model.PropertyName}} => {{model.FieldName}};
                """);
        }

        return ToString();
    }
}
