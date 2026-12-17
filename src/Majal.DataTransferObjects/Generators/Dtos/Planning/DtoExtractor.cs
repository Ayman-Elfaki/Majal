using Majal.Common.Abstractions;
using Majal.Generators.Dtos.Model;
using Microsoft.CodeAnalysis;

namespace Majal.Generators.Dtos.Planning;

/// <summary>
/// The extract step: reads one <c>[DtoFor&lt;T&gt;]</c> declaration and plans every source type it reaches. Everything
/// after this works on the equatable result only.
/// </summary>
internal static class DtoExtractor
{
    public const string DtoForAttribute = "Majal.DtoForAttribute`1";

    public static DtoUnit Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        var empty = new EquatableList<SourcePlan>([]);
        if (context.TargetSymbol is not INamedTypeSymbol dto ||
            context.Attributes.FirstOrDefault()?.AttributeClass?.TypeArguments.FirstOrDefault() is not INamedTypeSymbol source)
            return new DtoUnit(null, empty, new EquatableList<DiagnosticInfo>([]));

        if (PartialDeclarations.FindNonPartial(dto, ct) is { } nonPartial)
        {
            return new DtoUnit(null, empty, new EquatableList<DiagnosticInfo>([
                DiagnosticInfo.Create(DtoDiagnostics.TypeMustBePartial, nonPartial, nonPartial.Name, "DtoFor")
            ]));
        }

        var compilation = context.SemanticModel.Compilation;
        var settings = ReadSettings(context.Attributes[0], dto, compilation);
        var planner = new SourcePlanner(compilation, settings.FactoryName);
        var sourceKey = planner.Request(source);

        var ignored = new List<string>();
        var overrides = new List<MemberOverride>();
        var flatten = new List<FlattenRule>();
        var ignoredTypes = new List<string>();
        var includes = new List<string>();
        var diagnostics = new List<DiagnosticInfo>();

        foreach (var attribute in dto.GetAttributes())
        {
            if (attribute.AttributeClass is not { ContainingNamespace.Name: "Majal" } type) continue;

            switch (type.MetadataName)
            {
                case "DtoIgnoreAttribute":
                    ignored.AddRange(Strings(attribute));
                    break;
                case "DtoIncludeAttribute":
                    includes.AddRange(Strings(attribute).Where(s => !string.IsNullOrWhiteSpace(s)));
                    break;
                case "DtoIgnoreTypeAttribute`1":
                    ignoredTypes.Add(SourcePlanner.NameOf(type.TypeArguments[0]));
                    break;
                case "DtoFlattenAttribute`1":
                    flatten.Add(new FlattenRule(SourcePlanner.NameOf(type.TypeArguments[0]),
                        Named(attribute, "IsReversed")?.Value as bool? ?? false));
                    break;
                case "DtoMemberAttribute" when attribute.ConstructorArguments.FirstOrDefault().Value is string name:
                    overrides.Add(new MemberOverride(
                        name,
                        Named(attribute, "MapFrom")?.Value as string,
                        Named(attribute, "Nullable")?.Value as bool? ?? false,
                        (Named(attribute, "Using")?.Value as ITypeSymbol)?.ToFullyQualifiedName(),
                        (Named(attribute, "Dto")?.Value as ITypeSymbol)?.ToFullyQualifiedName(),
                        Named(attribute, "AsId")?.Value as bool? ?? false));
                    break;
            }
        }

        var plans = planner.Run(ct);

        // MapFrom paths are resolved against every source type of the DTO's family: the source and, when it is
        // polymorphic, each derived type (their DTOs share this declaration's configuration).
        var family = new List<string> { sourceKey };
        if (planner.PlanOf(sourceKey) is { IsPolymorphic: true } root) family.AddRange(root.Derived);

        var paths = new List<ResolvedPath>();
        foreach (var mapFrom in overrides.Where(o => o.MapFrom is not null))
        {
            var resolved = 0;
            foreach (var key in family)
            {
                if (planner.SymbolOf(key) is not { } symbol) continue;
                if (ResolvePath(planner, symbol, mapFrom.MapFrom!) is not { } path) continue;

                paths.Add(new ResolvedPath(key, mapFrom.Name, path.Access, path.Shape, path.Guards));
                resolved++;
            }

            if (resolved == 0)
            {
                diagnostics.Add(DiagnosticInfo.Create(DtoDiagnostics.UnknownConfigurationMember, dto,
                    "DtoMember", dto.Name, mapFrom.MapFrom!, $"isn't a readable member path on '{source.Name}'"));
            }
        }

        var declared = dto.GetMembers()
            .OfType<IPropertySymbol>()
            .Where(p => !p.IsImplicitlyDeclared && !p.IsStatic)
            .Select(p => new DeclaredProperty(p.Name, planner.Classify(p.Type, p.NullableAnnotation, request: false)))
            .ToList();

        var declaration = new DtoDeclaration(
            TypeShape.From(dto),
            LocationInfo.From(dto),
            AccessibilityOf(dto),
            sourceKey,
            settings,
            new EquatableList<string>(ignored),
            new EquatableList<MemberOverride>(overrides),
            new EquatableList<FlattenRule>(flatten),
            new EquatableList<string>(ignoredTypes),
            new EquatableList<string>(includes),
            new EquatableList<DeclaredProperty>(declared),
            new EquatableList<ResolvedPath>(paths),
            null);

        return new DtoUnit(
            declaration,
            new EquatableList<SourcePlan>(plans.OrderBy(p => p.Key, StringComparer.Ordinal)),
            new EquatableList<DiagnosticInfo>(diagnostics));
    }

    private static (string Access, ValueShape Shape, EquatableList<string>? Guards)? ResolvePath(SourcePlanner planner, ITypeSymbol type, string path)
    {
        var segments = path.Split('.');
        var access = new List<string>();
        var guardPath = new List<string>();
        List<string>? guards = null;
        ValueShape? shape = null;
        ITypeSymbol? current = type;

        for (var i = 0; i < segments.Length; i++)
        {
            if (current is null) return null;

            var member = planner.MembersOf(current).FirstOrDefault(m => m.Name == segments[i]);
            if (member.Name is null) return null;

            var isIntermediate = i < segments.Length - 1;
            if (isIntermediate && member.Shape.IsNullable)
            {
                guards ??= [];
                guards.Add(string.Join(".", guardPath.Append(member.Name)));
                access.Add(member.Shape.IsValueType ? $"{member.Name}.Value" : member.Name);
                guardPath.Add(member.Shape.IsValueType ? $"{member.Name}.Value" : member.Name);
            }
            else
            {
                access.Add(member.Name);
                guardPath.Add(member.Name);
            }

            shape = member.Shape;
            current = member.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n
                ? n.TypeArguments[0]
                : member.Type;
        }

        if (shape is null) return null;
        return (string.Join(".", access), shape, guards is null ? null : new EquatableList<string>(guards));
    }

    private static DtoSettings ReadSettings(AttributeData attribute, INamedTypeSymbol dto, Compilation compilation)
    {
        var config = compilation.Assembly.GetAttributes()
            .FirstOrDefault(a => a.AttributeClass is { Name: "DtoConfigAttribute", ContainingNamespace.Name: "Majal" });

        T? Setting<T>(string name) where T : class =>
            Named(attribute, name)?.Value as T ?? Named(config, name)?.Value as T;

        int? Enum(string name) =>
            Named(attribute, name)?.Value as int? ?? Named(config, name)?.Value as int?;

        var mode = (NestedDtoMode)(Enum("NestedDtos") ?? 0);

        return new DtoSettings(
            Setting<string>("FactoryMethod") ?? "Create",
            Setting<string>("Prefix") ?? (mode == NestedDtoMode.PerRoot ? dto.Name : ""),
            Setting<string>("Suffix") ?? "Dto",
            (NameMatchingStrategy)(Enum("NameMatching") ?? 0),
            (MapDirection)(Enum("Directions") ?? (int)MapDirection.TwoWay),
            mode,
            Named(attribute, "ExpectedVersion")?.Value as bool? ?? Named(config, "ExpectedVersion")?.Value as bool? ?? false,
            Named(attribute, "RequiredStrings")?.Value as bool? ?? Named(config, "RequiredStrings")?.Value as bool? ?? false);
    }

    private static TypedConstant? Named(AttributeData? attribute, string name)
    {
        if (attribute is null) return null;
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key == name) return argument.Value;
        }

        return null;
    }

    private static IEnumerable<string> Strings(AttributeData attribute)
    {
        foreach (var argument in attribute.ConstructorArguments)
        {
            if (argument.Kind == TypedConstantKind.Array)
            {
                foreach (var value in argument.Values)
                    if (value.Value is string s) yield return s;
            }
            else if (argument.Value is string single)
            {
                yield return single;
            }
        }
    }

    private static string AccessibilityOf(INamedTypeSymbol symbol) => symbol.DeclaredAccessibility switch
    {
        Accessibility.Private => "private",
        Accessibility.Internal => "internal",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedOrInternal => "protected internal",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "public"
    };
}
