using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majal.Common.Abstractions;
using Majal.Generators.Dtos.Model;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Dtos.Planning;

/// <summary>
/// Plans how domain types map, starting from one type and following every factory parameter that needs a nested DTO.
/// The only part of the DTO generator that reads symbols; it knows nothing about DTOs, names or configuration.
/// </summary>
internal sealed class SourcePlanner(Compilation compilation, string factoryName)
{
    private readonly MajalOptions _options = OptionsCache.GetValue(compilation, c => new StrongBox<MajalOptions>(MajalOptions.Read(c))).Value;
    private readonly Dictionary<string, SourcePlan> _plans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, INamedTypeSymbol> _symbols = new(StringComparer.Ordinal);
    private readonly Queue<INamedTypeSymbol> _queue = new();

    private static readonly ConditionalWeakTable<Compilation, StrongBox<MajalOptions>> OptionsCache = new();
    private static readonly ConditionalWeakTable<Compilation, DerivedTypeIndex> DerivedCache = new();

    public string FactoryName => factoryName;

    /// <summary>Asks for <paramref name="type"/> to be planned and returns its plan key.</summary>
    public string Request(INamedTypeSymbol type)
    {
        var key = SourcePlan.KeyOf(NameOf(type), factoryName);
        if (_symbols.ContainsKey(key)) return key;

        _symbols[key] = type;
        _queue.Enqueue(type);
        return key;
    }

    public INamedTypeSymbol? SymbolOf(string key) => _symbols.TryGetValue(key, out var symbol) ? symbol : null;

    /// <summary>Plans every requested type and every type they reach.</summary>
    public IReadOnlyCollection<SourcePlan> Run(CancellationToken ct)
    {
        while (_queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var plan = Plan(_queue.Dequeue());
            _plans[plan.Key] = plan;
        }

        return _plans.Values;
    }

    public SourcePlan? PlanOf(string key) => _plans.TryGetValue(key, out var plan) ? plan : null;

    private SourcePlan Plan(INamedTypeSymbol type)
    {
        var factory = FindFactory(type);
        var parameters = new List<ParamPlan>();
        var factoryXml = factory?.GetDocumentationCommentXml();

        foreach (var parameter in factory?.Parameters ?? ImmutableArray<IParameterSymbol>.Empty)
        {
            parameters.Add(new ParamPlan(
                parameter.Name,
                parameter.Type.ToFullyQualifiedName(),
                Classify(parameter.Type, parameter.NullableAnnotation, request: true),
                Docs.Param(factoryXml, parameter.Name),
                parameter.Type.SpecialType == SpecialType.System_String ? DeclaredMaxLength(type, parameter.Name) : null));
        }

        var derived = new List<string>();
        if (factory is null && type.IsAbstract)
        {
            foreach (var candidate in DerivedCache.GetValue(compilation, DerivedTypeIndex.Build).Of(type))
            {
                if (FindFactory(candidate) is not null) derived.Add(Request(candidate));
            }
        }

        var kind = IsValueObject(type) ? SourceKind.ValueObject : IsEntity(type) ? SourceKind.Entity : SourceKind.Other;

        return new SourcePlan(
            SourcePlan.KeyOf(NameOf(type), factoryName),
            NameOf(type),
            type.Name,
            kind,
            type.IsAbstract,
            type.IsValueType,
            factoryName,
            factory is not null,
            new EquatableList<ParamPlan>(parameters),
            new EquatableList<SourceMember>(MembersOf(type).Select(m => new SourceMember(m.Name, m.Shape))),
            new EquatableList<string>(derived),
            LocaleTypeOf(type),
            kind == SourceKind.Entity ? IdTypeOf(type).Name : null,
            Docs.Summary(factoryXml) ?? Docs.Format(type.GetDocumentationCommentXml()),
            new EquatableList<string>(IgnoredMembersOf(type)));
    }

    /// <summary>
    /// The length a string member is limited to in the source type: a <c>const int Max{Name}Length</c> on the type (or a
    /// base type), or <c>[MaxLength]</c>/<c>[StringLength]</c> on the property of the same name.
    /// </summary>
    private static int? DeclaredMaxLength(INamedTypeSymbol type, string parameterName)
    {
        var name = string.IsNullOrEmpty(parameterName)
            ? parameterName
            : char.ToUpperInvariant(parameterName[0]) + parameterName.Substring(1);

        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers($"Max{name}Length"))
            {
                if (member is IFieldSymbol { IsConst: true, Type.SpecialType: SpecialType.System_Int32, ConstantValue: int max })
                    return max;
            }

            foreach (var member in current.GetMembers(name))
            {
                if (member is not IPropertySymbol property) continue;
                foreach (var attribute in property.GetAttributes())
                {
                    if (attribute.AttributeClass is not { } attributeClass ||
                        attributeClass.ContainingNamespace?.ToDisplayString() != "System.ComponentModel.DataAnnotations" ||
                        attributeClass.Name is not ("MaxLengthAttribute" or "StringLengthAttribute") ||
                        attribute.ConstructorArguments.Length != 1 ||
                        attribute.ConstructorArguments[0].Value is not int length)
                        continue;
                    return length;
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> IgnoredMembersOf(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member.GetAttributes().Any(a => a.AttributeClass is { Name: "DtoIgnoreAttribute", ContainingNamespace.Name: "Majal" }))
                    yield return member.Name;
            }
        }
    }

    /// <summary>A readable member, with the symbol's type when there is one (members other generators add have none).</summary>
    public readonly record struct Member(string Name, ITypeSymbol? Type, ValueShape Shape);

    /// <summary>
    /// The public readable properties and fields of <paramref name="type"/> and its base types, plus the members other
    /// Majal generators add: <c>Id</c>, <c>CreatedAt</c>/<c>UpdatedAt</c>, <c>DeletedAt</c>/<c>IsDeleted</c>,
    /// <c>SortOrder</c>, <c>Locale</c> and a single-value object's <c>Value</c>. Those aren't visible to this generator.
    /// </summary>
    public List<Member> MembersOf(ITypeSymbol type)
    {
        var members = new List<Member>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        void Add(string name, ITypeSymbol? memberType, ValueShape shape)
        {
            if (names.Add(name)) members.Add(new Member(name, memberType, shape));
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var symbol in current.GetMembers())
            {
                if (symbol.IsStatic || symbol.DeclaredAccessibility != Accessibility.Public) continue;

                switch (symbol)
                {
                    case IPropertySymbol { IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public } property:
                        Add(property.Name, property.Type, Classify(property.Type, property.NullableAnnotation, request: false));
                        break;
                    case IFieldSymbol { IsImplicitlyDeclared: false } field:
                        Add(field.Name, field.Type, Classify(field.Type, field.NullableAnnotation, request: false));
                        break;
                }
            }
        }

        if (type is not INamedTypeSymbol named) return members;

        if (DomainTraitReader.FindInHierarchy(named, DomainTraits.Entity) is not null)
        {
            var (idName, idSymbol, idIsValueType) = IdTypeOf(named);
            Add("Id", idSymbol, new ValueShape(ShapeKind.Scalar, idName, false, idIsValueType, CollectionKind.None));
        }

        var dateTimeOffset = new ValueShape(ShapeKind.Scalar, "global::System.DateTimeOffset", false, true, CollectionKind.None);
        if (DomainTraitReader.FindInHierarchy(named, DomainTraits.Auditable) is not null)
        {
            Add("CreatedAt", null, dateTimeOffset);
            Add("UpdatedAt", null, dateTimeOffset);
        }

        if (DomainTraitReader.FindInHierarchy(named, DomainTraits.SoftDeletable) is not null)
        {
            Add("DeletedAt", null, dateTimeOffset with { IsNullable = true });
            Add("IsDeleted", null, new ValueShape(ShapeKind.Scalar, "bool", false, true, CollectionKind.None));
        }

        if (DomainTraitReader.FindInHierarchy(named, DomainTraits.Sortable) is not null)
            Add("SortOrder", null, new ValueShape(ShapeKind.Scalar, "int", false, true, CollectionKind.None));

        if (LocaleTypeOf(named) is { } locale)
            Add("Locale", null, new ValueShape(ShapeKind.Scalar, locale, false, false, CollectionKind.None));

        if (DomainTraitReader.TypeArgument(DomainTraitReader.GetAttribute(named, DomainTraits.ValueObject)) is { } value)
            Add("Value", value, Classify(value, NullableAnnotation.NotAnnotated, request: false));

        return members;
    }

    /// <summary>Classifies a type; with <paramref name="request"/>, nested types are planned too.</summary>
    public ValueShape Classify(ITypeSymbol type, NullableAnnotation annotation, bool request)
    {
        var nullable = annotation == NullableAnnotation.Annotated;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } wrapper)
        {
            nullable = true;
            type = wrapper.TypeArguments[0];
        }

        var (element, collection) = CollectionOf(type);
        if (collection == null) return Element(type, request) with { IsNullable = nullable, Collection = CollectionKind.None };

        // An element type that is Nullable<T> is carried as T?; the DTO keeps the annotation in the type name.
        var shape = Element(element!, request);
        return shape with { IsNullable = nullable, Collection = collection.Value };
    }

    private ValueShape Element(ITypeSymbol type, bool request)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } wrapper)
        {
            // Only inside a collection: List<int?> is carried as IReadOnlyList<int?>.
            var inner = Element(wrapper.TypeArguments[0], request);
            return inner.Kind == ShapeKind.Scalar ? inner with { TypeName = inner.TypeName + "?" } : inner with { Kind = ShapeKind.Unsupported };
        }

        var name = NameOf(type);
        var shape = new ValueShape(ShapeKind.Unsupported, name, false, type.IsValueType, CollectionKind.None);

        if (type is ITypeParameterSymbol) return shape with { Kind = ShapeKind.Scalar };
        if (type is not INamedTypeSymbol named) return IsScalar(type) ? shape with { Kind = ShapeKind.Scalar } : shape;

        if (IsValueObject(named))
        {
            if (SingleValueOf(named) is { } single)
                return shape with
                {
                    Kind = ShapeKind.Wrapped, Underlying = single.Type, Accessor = single.Accessor,
                    UnderlyingIsValueType = single.IsValueType
                };

            return shape with { Kind = ShapeKind.Nested, Target = TargetOf(named, request) };
        }

        if (IsAggregate(named))
        {
            var id = IdTypeOf(named);
            return shape with { Kind = ShapeKind.Reference, Underlying = id.Name, UnderlyingIsValueType = id.IsValueType };
        }

        if (IsEntity(named))
        {
            var id = IdTypeOf(named);
            return shape with
            {
                Kind = ShapeKind.Nested, Underlying = id.Name, UnderlyingIsValueType = id.IsValueType,
                Target = TargetOf(named, request)
            };
        }

        return IsScalar(named) ? shape with { Kind = ShapeKind.Scalar } : shape;
    }

    private string TargetOf(INamedTypeSymbol type, bool request) =>
        request ? Request(type) : SourcePlan.KeyOf(NameOf(type), factoryName);

    private static (ITypeSymbol? Element, CollectionKind? Kind) CollectionOf(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_String) return (null, null);
        if (type is IArrayTypeSymbol { Rank: 1 } array) return (array.ElementType, CollectionKind.Array);
        if (type is not INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named) return (null, null);

        var kind = named.OriginalDefinition.ToDisplayString() switch
        {
            "System.Collections.Generic.IEnumerable<T>" => CollectionKind.Enumerable,
            "System.Collections.Generic.IReadOnlyCollection<T>" => CollectionKind.Enumerable,
            "System.Collections.Generic.IReadOnlyList<T>" => CollectionKind.Enumerable,
            "System.Collections.Generic.ICollection<T>" => CollectionKind.List,
            "System.Collections.Generic.IList<T>" => CollectionKind.List,
            "System.Collections.Generic.List<T>" => CollectionKind.List,
            "System.Collections.Generic.ISet<T>" => CollectionKind.Set,
            "System.Collections.Generic.IReadOnlySet<T>" => CollectionKind.Set,
            "System.Collections.Generic.HashSet<T>" => CollectionKind.Set,
            _ => (CollectionKind?)null
        };

        return kind is null ? (null, null) : (named.TypeArguments[0], kind);
    }

    private static bool IsScalar(ITypeSymbol type)
    {
        if (type.SpecialType is not (SpecialType.None or SpecialType.System_Object)) return true;
        if (type.TypeKind == TypeKind.Enum) return true;

        return type.AllInterfaces.Any(i => i.MetadataName is "IParsable`1" or "IDictionary`2" or "IReadOnlyDictionary`2") ||
               type.MetadataName is "IDictionary`2" or "IReadOnlyDictionary`2";
    }

    public static bool IsValueObject(INamedTypeSymbol type) =>
        type.AllInterfaces.Any(i => i.MetadataName is "IValueObject" or "IValueObject`1" && IsMajal(i)) ||
        DomainTraitReader.FindInHierarchy(type, DomainTraits.ValueObject) is not null;

    public static bool IsEntity(INamedTypeSymbol type) =>
        type.AllInterfaces.Any(i => i.MetadataName == "IEntity`1" && IsMajal(i)) ||
        DomainTraitReader.FindInHierarchy(type, DomainTraits.Entity) is not null;

    private static bool IsAggregate(INamedTypeSymbol type) =>
        type.AllInterfaces.Any(i => i.MetadataName == "IAggregate`1" && IsMajal(i)) ||
        DomainTraitReader.FindInHierarchy(type, DomainTraits.Aggregate) is not null;

    private static bool IsMajal(INamedTypeSymbol type) =>
        type.ContainingNamespace is { Name: KnownAttributes.Namespace, ContainingNamespace.IsGlobalNamespace: true };

    /// <summary>A single-value object's carried type and the member that holds it.</summary>
    private (string Type, string? Accessor, bool IsValueType)? SingleValueOf(INamedTypeSymbol type)
    {
        if (DomainTraitReader.TypeArgument(DomainTraitReader.GetAttribute(type, DomainTraits.ValueObject)) is { } value)
            return (NameOf(value), "Value", value.IsValueType);

        if (type.AllInterfaces.FirstOrDefault(i => i.MetadataName == "IValueObject`1" && IsMajal(i)) is { } generic)
            return (NameOf(generic.TypeArguments[0]), "Value", generic.TypeArguments[0].IsValueType);

        if (FindFactory(type) is not { Parameters.Length: 1 } factory) return null;

        var parameter = factory.Parameters[0];
        var properties = MembersOf(type).Where(m => m.Type is not null).ToList();
        var accessor = properties.FirstOrDefault(m => string.Equals(m.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)).Name ??
                       properties.FirstOrDefault(m => m.Name is "Value" or "Amount" or "Content").Name;

        return (NameOf(parameter.Type), accessor, parameter.Type.IsValueType);
    }

    private (string Name, ITypeSymbol? Symbol, bool IsValueType) IdTypeOf(INamedTypeSymbol type)
    {
        var entity = DomainTraitReader.FindInHierarchy(type, DomainTraits.Entity);
        if (DomainTraitReader.TypeArgument(entity is null ? null : DomainTraitReader.GetAttribute(entity, DomainTraits.Entity)) is { } id)
            return (NameOf(id), id, id.IsValueType);

        if (type.AllInterfaces.FirstOrDefault(i => i.MetadataName == "IEntity`1" && IsMajal(i)) is { } contract)
            return (NameOf(contract.TypeArguments[0]), contract.TypeArguments[0], contract.TypeArguments[0].IsValueType);

        return (_options.Entity.DefaultIdType, null, _options.Entity.IsDefaultIdTypeValueType);
    }

    private string? LocaleTypeOf(INamedTypeSymbol type)
    {
        if (DomainTraitReader.FindInHierarchy(type, DomainTraits.Translatable) is not { } translatable) return null;

        var attribute = DomainTraitReader.GetAttribute(translatable, DomainTraits.Translatable);
        return DomainTraitReader.TypeArgument(attribute) is { } locale
            ? NameOf(locale)
            : _options.Translatable.DefaultLocaleType ?? "string";
    }

    /// <summary>The static factory method that returns <paramref name="type"/>, declared on it or a base type.</summary>
    public IMethodSymbol? FindFactory(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers(factoryName))
            {
                if (member is IMethodSymbol { IsStatic: true } method &&
                    SymbolEqualityComparer.Default.Equals(method.ReturnType, type))
                    return method;
            }
        }

        return null;
    }

    /// <summary>A type's fully qualified name without a nullable annotation.</summary>
    public static string NameOf(ITypeSymbol type) =>
        type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToFullyQualifiedName();
}

/// <summary>Every class in the compilation by the abstract types it derives from; built once per compilation.</summary>
internal sealed class DerivedTypeIndex
{
    private readonly Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>> _derived = new(SymbolEqualityComparer.Default);

    public IReadOnlyList<INamedTypeSymbol> Of(INamedTypeSymbol type) =>
        _derived.TryGetValue(type.OriginalDefinition, out var list) ? list : [];

    public static DerivedTypeIndex Build(Compilation compilation)
    {
        var index = new DerivedTypeIndex();
        var types = new List<INamedTypeSymbol>();
        Collect(compilation.Assembly.GlobalNamespace, types);

        foreach (var type in types.Where(t => t is { TypeKind: TypeKind.Class, IsAbstract: false }))
        {
            for (var current = type.BaseType; current is not null; current = current.BaseType)
            {
                if (!current.IsAbstract) continue;
                if (!index._derived.TryGetValue(current.OriginalDefinition, out var list))
                    index._derived[current.OriginalDefinition] = list = [];
                list.Add(type);
            }
        }

        return index;
    }

    private static void Collect(INamespaceOrTypeSymbol container, List<INamedTypeSymbol> types)
    {
        foreach (var member in container.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol ns:
                    Collect(ns, types);
                    break;
                case INamedTypeSymbol type:
                    types.Add(type);
                    Collect(type, types);
                    break;
            }
        }
    }
}

/// <summary>XML documentation turned into <c>///</c> lines for generated members.</summary>
internal static class Docs
{
    public static string? Summary(string? xml) => Element(xml, "<summary>(.*?)</summary>");

    public static string? Param(string? xml, string name) =>
        Element(xml, $"""<param name="{Regex.Escape(name)}">(.*?)</param>""");

    /// <summary>A whole documentation comment, without the <c>&lt;member&gt;</c> wrapper.</summary>
    public static string? Format(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;

        var lines = xml!.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("<member", StringComparison.Ordinal) &&
                        !l.StartsWith("</member", StringComparison.Ordinal))
            .ToList();

        return lines.Count == 0 ? null : string.Join("\n", lines.Select(l => "/// " + l));
    }

    private static string? Element(string? xml, string pattern)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;

        var match = Regex.Match(xml!, pattern, RegexOptions.Singleline);
        if (!match.Success) return null;

        var lines = match.Groups[1].Value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        return lines.Count == 0
            ? null
            : $"/// <summary>\n{string.Join("\n", lines.Select(l => "/// " + l))}\n/// </summary>";
    }
}
