using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.ValueObjects;

/// <summary>Implements structural equality, comparison, parsing and conversions on <c>[ValueObject]</c> types.</summary>
[Generator]
public sealed class ValueObjectGenerator : IIncrementalGenerator
{
    public readonly record struct PropertyData(string Name, string Type);

    public readonly record struct ValueData(
        string GenericType,
        bool IsEnum = false,
        bool IsFlagsEnum = false,
        EquatableList<string>? EnumMembers = null);

    /// <param name="Value">The wrapped value for <c>[ValueObject&lt;T&gt;]</c>; null for multi-property value objects.</param>
    /// <param name="DeclaresCreate">The user wrote <c>static T Create(TValue)</c>, so none is generated.</param>
    public readonly record struct ValueObjectData(
        TypeShape Shape,
        ValueData? Value,
        int? MaxLength,
        EquatableList<PropertyData> Properties,
        bool DeclaresCreate,
        bool DeclaresTryCreate,
        bool DeclaresEqualityComponents,
        bool DeclaresToString,
        bool DeclaresTryParse)
    {
        public string TypeName => Shape.NameWithTypeParameters;
        public bool IsStruct => Shape.IsValueType;
    }

    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string ValueObjectAttributeName = nameof(ValueObjectAttribute);

    public static readonly Feature<ValueObjectData, bool, ValueObjectData> Feature = new()
    {
        Attributes = [KnownAttributes.ValueObject, KnownAttributes.ValueObjectOfT],
        Suffix = "ValueObject",
        Predicate = FeaturePipeline.IsClassOrStruct,
        Extract = Extract,
        Options = static _ => true,
        Resolve = static (data, _) => data,
        Shape = static data => data.Shape,
        Render = static data => new ValueObjectTemplate { Data = data }.TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.Register(Feature);

    private static Extracted<ValueObjectData> Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        var (symbol, problem) = Targets.Check(context, "ValueObject", allowRecords: false, ct);
        if (problem is { } p) return Extracted<ValueObjectData>.Report(p);
        if (symbol is null) return Extracted<ValueObjectData>.Skip;

        ValueData? value = null;
        if (DomainTraitReader.TypeArgument(context.Attributes.FirstOrDefault()) is { } valueType)
        {
            for (var current = symbol; current is not null; current = current.ContainingType)
            {
                if (current.IsGenericType)
                {
                    return Extracted<ValueObjectData>.Report(
                        DiagnosticInfo.Create(MajalDiagnostics.GenericSingleValueObject, symbol, symbol.Name));
                }
            }

            var isEnum = valueType.TypeKind == TypeKind.Enum;
            var memberNames = new HashSet<string>(symbol.GetMembers().Select(m => m.Name), StringComparer.Ordinal);
            value = new ValueData(
                valueType.ToFullyQualifiedName(),
                isEnum,
                isEnum && valueType.GetAttributes().Any(a => a.AttributeClass?.Name is "FlagsAttribute"),
                isEnum
                    ? new EquatableList<string>(valueType.GetMembers().OfType<IFieldSymbol>()
                        .Where(f => f is { IsConst: true, HasConstantValue: true } && !memberNames.Contains(f.Name))
                        .Select(f => f.Name))
                    : null);
        }

        var properties = symbol.GetMembers().OfType<IPropertySymbol>()
            .Where(p => !p.IsStatic && !p.IsIndexer && p.GetMethod?.DeclaredAccessibility is Accessibility.Public)
            .Select(p => new PropertyData(p.Name, p.Type.ToFullyQualifiedName()));

        var maxLength = symbol.GetMembers("MaxLength").OfType<IFieldSymbol>()
            .FirstOrDefault(f => f is { IsConst: true, Type.SpecialType: SpecialType.System_Int32 })?.ConstantValue as int?;

        var methods = symbol.GetMembers().OfType<IMethodSymbol>().ToList();

        return new ValueObjectData(
            TypeShape.From(symbol),
            value,
            maxLength,
            new EquatableList<PropertyData>(properties),
            DeclaresCreate: methods.Any(m => m is { Name: ValueObjectTemplate.FactoryMethodName, IsStatic: true, Parameters.Length: 1 } &&
                                             SymbolEqualityComparer.Default.Equals(m.ReturnType, symbol)),
            DeclaresTryCreate: methods.Any(m => m is { Name: "TryCreate", IsStatic: true, Parameters.Length: 1 }),
            DeclaresEqualityComponents: methods.Any(m => m is { Name: ValueObjectTemplate.EqualityMethodName, IsStatic: false, Parameters.Length: 0 }),
            DeclaresToString: methods.Any(m => m is { Name: nameof(ToString), IsStatic: false, Parameters.Length: 0 }),
            DeclaresTryParse: methods.Any(m => m is { Name: "TryParse", IsStatic: true, Parameters.Length: 3 }));
    }
}
