using System.Text;
using System.Text.RegularExpressions;
using Majal.Common.Abstractions;
using Majal.Generators.Dtos.Models;
using Majal.Generators.Dtos.ParameterHandlers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Majal.Common.Abstractions.Constants;
using static Majal.Generators.Dtos.ParameterHandlers.ParameterResolution;

namespace Majal.Generators.Dtos;

[Generator]
public sealed class DtoForGenerator : IIncrementalGenerator
{
    private static readonly IParameterHandler[] Handlers =
    [
        new ValueObjectParameterHandler(),
        new AggregateParameterHandler(),
        new EntityParameterHandler(),
        new DefaultParameterHandler()
    ];

    private static ParameterOutcome? ProcessParameter(ParameterContext ctx)
    {
        var (elementType, isCollection) = ctx.Parameter.Type.GetCollectionInfo();
        var (unwrappedType, isNullable) = elementType.UnwrapNullable();

        var handler = Handlers.First(h => h.IsApplicable(unwrappedType));
        return handler.Resolve(ctx, unwrappedType, isCollection, isNullable);
    }

    private const string DtoAttribute = $"Majal.{nameof(DtoForAttribute<object>)}`1";

    /// <summary>The attribute's metadata name without namespace, as <c>AttributeClass.MetadataName</c> reports it.</summary>
    private const string GenericAttributeFullName = $"{nameof(DtoForAttribute<object>)}`1";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var dtos = context.SyntaxProvider
            .ForAttributeWithMetadataName(DtoAttribute, Filter, Transform)
            .Where(static d => d is not null)
            .Select(static (d, _) => d!.Value)
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Extract);

        context.RegisterSourceOutput(dtos, Generate);
    }

    private static void Generate(SourceProductionContext context, DtoData data)
    {
        if (data.Diagnostics is not null)
        {
            foreach (var diag in data.Diagnostics)
            {
                var descriptor = new DiagnosticDescriptor(
                    diag.Id,
                    diag.Title,
                    diag.Message,
                    "Majal.DTO",
                    diag.Severity,
                    isEnabledByDefault: true);

                context.ReportDiagnostic(Diagnostic.Create(descriptor, diag.Location?.ToLocation() ?? Location.None));
            }
        }

        var template = new DtoForTemplate { Data = data };
        var code = template.TransformText();
        context.AddSource(GetSourceFileName(data), SourceText.From(code, Encoding.UTF8));
    }

    private static string GetSourceFileName(DtoData data)
    {
        // The namespace keeps DTOs with the same name in different namespaces from colliding.
        var ns = data.Namespace.Replace("namespace ", "").TrimEnd(';').Trim();
        var prefix = ns.Length == 0 ? "" : $"{ns}.";

        if (data.ParentTypeDeclarations.Count == 0) return $"{prefix}{data.RawDtoName}.g.cs";

        var parentNames = string.Join("_", data.ParentTypeDeclarations.Select(GetSanitizeTypeDeclaration));
        return $"{prefix}{parentNames}_{data.RawDtoName}.g.cs";

        static string GetSanitizeTypeDeclaration(string declaration) =>
            declaration.Split([' '], StringSplitOptions.RemoveEmptyEntries).Last()
                .Replace('<', '_').Replace('>', '_').Replace(',', '_')
                .Replace(" ", "_").Replace(".", "_");
    }

    private static bool Filter(SyntaxNode node, CancellationToken token) =>
        node is ClassDeclarationSyntax or RecordDeclarationSyntax;

    private static DtoData? Transform(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol dtoSymbol) return null;

        var attribute = context.Attributes
            .FirstOrDefault(a => a.AttributeClass?.MetadataName == GenericAttributeFullName);

        if (attribute?.AttributeClass?.TypeArguments.Length == 0) return null;

        if (attribute?.AttributeClass?.TypeArguments[0] is not INamedTypeSymbol sourceSymbol) return null;

        var compilation = context.SemanticModel.Compilation;

        var dtoContext = DtoConfigReader.CreateContext(dtoSymbol, sourceSymbol, attribute, compilation);

        dtoContext.Graph.Register(sourceSymbol, dtoContext.DtoName);
        var rootData = GetDtoData(dtoContext);
        if (rootData is { } data) dtoContext.Graph.Complete(sourceSymbol, data);
        return rootData;
    }

    private static string? GetTranslatableLocaleType(INamedTypeSymbol sourceSymbol, Compilation? compilation)
    {
        var translatableAttribute = sourceSymbol.GetAnyMajalAttribute(nameof(TranslatableAttribute));
        if (translatableAttribute?.AttributeClass is { TypeArguments.Length: > 0 })
            return translatableAttribute.AttributeClass.TypeArguments[0]
                .ToDisplayString(FullPropertyTypeFormat);

        if (translatableAttribute is null) return null;

        var optionsAttr = compilation?.Assembly.GetMajalAttribute(nameof(TranslatableOptionsAttribute));
        if (optionsAttr is not null)
        {
            var named = optionsAttr.GetNamedArgumentValue<INamedTypeSymbol>(nameof(TranslatableOptionsAttribute
                .DefaultLocaleType));
            if (named is not null) return named.ToDisplayString(FullPropertyTypeFormat);

            if (optionsAttr.ConstructorArguments.Length > 0 &&
                optionsAttr.ConstructorArguments[0].Kind == TypedConstantKind.Type &&
                optionsAttr.ConstructorArguments[0].Value is INamedTypeSymbol ctorType)
            {
                return ctorType.ToDisplayString(FullPropertyTypeFormat);
            }
        }

        return StringType;
    }

    internal static DtoData? GetDtoData(DtoContext context)
    {
        var createMethod = FindFactoryMethod(context.SourceSymbol, context.FactoryMethodName);

        var excludedProperties =
            new HashSet<string>(context.ExcludedProperties ?? [], StringComparer.OrdinalIgnoreCase);

        if (context.ExcludedTypeProperties != null)
        {
            if (context.ExcludedTypeProperties.TryGetValue(context.SourceSymbol.Name, out var typeSpecificProperties) ||
                context.ExcludedTypeProperties.TryGetValue(context.SourceSymbol.ToDisplayString(FullPropertyTypeFormat),
                    out typeSpecificProperties))
            {
                excludedProperties.UnionWith(typeSpecificProperties);
            }
        }

        var nullableProperties =
            new HashSet<string>(context.NullableProperties ?? [], StringComparer.OrdinalIgnoreCase);

        if (createMethod is null && context.Compilation is not null && context.SourceSymbol is { IsAbstract: true })
        {
            var derivedMethods = FindFactoryMethodsInDerivedTypes(context.SourceSymbol, context.FactoryMethodName,
                context.Compilation);

            if (derivedMethods.Count > 0)
            {
                var derivedDtos = new List<DtoData>();
                var derivedTypes = new List<DerivedTypeInfo>();

                foreach (var method in derivedMethods)
                {
                    var derivedSymbol = method.ContainingType;
                    var derivedDtoName = $"{context.DtoNamePrefix}{derivedSymbol.Name}{context.DtoNameSuffix}";

                    EquatableList<SourceMemberMap>? dtForwardMappings = null;

                    if (context.Graph.Register(derivedSymbol, derivedDtoName))
                    {
                        var derivedContext = context with
                        {
                            IsRoot = false,
                            DtoName = derivedDtoName,
                            RawDtoName = derivedDtoName,
                            SourceSymbol = derivedSymbol,
                            DtoSymbol = null
                        };

                        var derivedData = GetDtoData(derivedContext);

                        if (derivedData != null)
                        {
                            var updatedData = derivedData.Value with { BaseDtoName = context.DtoName };
                            context.Graph.Complete(derivedSymbol, updatedData);
                            derivedDtos.Add(updatedData);
                            dtForwardMappings = updatedData.ForwardMappings;
                        }
                    }
                    else if (context.Graph.TryGetNode(derivedSymbol, out var existingNode) &&
                             existingNode.Data.HasValue)
                    {
                        dtForwardMappings = existingNode.Data.Value.ForwardMappings;
                    }

                    derivedTypes.Add(new DerivedTypeInfo(
                        derivedDtoName,
                        derivedSymbol.Name,
                        derivedSymbol.ToDisplayString(FullPropertyTypeFormat),
                        dtForwardMappings));
                }

                var commonParameters = GetCommonParameters(derivedDtos);

                if (commonParameters.Length > 0)
                {
                    for (var i = 0; i < derivedDtos.Count; i++)
                    {
                        var derivedDto = derivedDtos[i];

                        var uniqueParameters = derivedDto.Parameters
                            .Where(p => commonParameters.All(cp => cp.Declaration != p.Declaration))
                            .ToArray();

                        var updatedData = derivedDto with
                        {
                            Accessibility = context.Accessibility,
                            Parameters = new EquatableList<ParameterData>([.. uniqueParameters])
                        };

                        derivedDtos[i] = updatedData;
                        if (context.Graph.TryGetNode(derivedDto.DtoName, out var derivedNode))
                            context.Graph.Complete(derivedNode.SourceSymbol, updatedData);
                    }
                }

                var xmlDocs = FormatXmlDocs(context.SourceSymbol.GetDocumentationCommentXml());

                var nestedDtos =
                    context.IsRoot
                        ? context.Graph.GetCompletedDtos(context.SourceSymbol).ToArray()
                        : [];

                return new DtoData(
                    context.Namespace,
                    context.DtoName,
                    context.RawDtoName,
                    context.ParentTypeDeclarations,
                    context.Accessibility,
                    xmlDocs,
                    null,
                    context.IsRecord,
                    [.. derivedTypes],
                    commonParameters,
                    nestedDtos,
                    sourceTypeName: context.SourceSymbol.ToDisplayString(FullPropertyTypeFormat),
                    sourceSimpleName: context.SourceSymbol.Name,
                    translatableLocaleType: GetTranslatableLocaleType(context.SourceSymbol, context.Compilation),
                    directions: context.Directions,
                    nameMatching: context.NameMatching
                );
            }
        }

        if (createMethod is null) return null;

        var methodXml = createMethod.GetDocumentationCommentXml();
        var translatableLocaleType = GetTranslatableLocaleType(context.SourceSymbol, context.Compilation);
        var parameters = new List<ParameterData>();
        var reconstructionArguments = new List<FactoryArgument>();
        var canReconstruct = true;

        foreach (var p in createMethod.Parameters)
        {
            if (translatableLocaleType is not null &&
                string.Equals(p.Name, "locale", StringComparison.OrdinalIgnoreCase))
            {
                var localeParameterType = p.Type.ToDisplayString(FullPropertyTypeFormat);
                if (localeParameterType != translatableLocaleType && localeParameterType != StringType)
                {
                    canReconstruct = false;
                    continue;
                }

                var requiresToString = localeParameterType != translatableLocaleType;
                reconstructionArguments.Add(new FactoryArgument(p.Name, ReconstructKind.Locale, "Locale",
                    requiresToString ? "ToString" : null));
                continue;
            }

            if (excludedProperties.Contains(p.Name))
            {
                canReconstruct = false;
                continue;
            }

            var (elementTypeCheck, _) = p.Type.GetCollectionInfo();
            if (IsParameterExcluded(elementTypeCheck, context.ExcludedTypes))
            {
                canReconstruct = false;
                continue;
            }

            var ctx = new ParameterContext(p, context, excludedProperties, methodXml);
            var outcome = ProcessParameter(ctx);
            if (outcome is null)
            {
                canReconstruct = false;
                continue;
            }

            foreach (var result in outcome.Value.Properties)
            {
                parameters.Add(ApplyNullable(result, nullableProperties));
            }

            if (outcome.Value.Reconstruction is not { } reconstruction)
            {
                canReconstruct = false;
                continue;
            }

            reconstructionArguments.Add(ApplyNullableToReconstruction(reconstruction, nullableProperties));
        }

        if (context.IncludedProperties is { Length: > 0 })
        {
            var sourceMembers = ForwardMappingBuilder.GetAllSourceMembers(context.SourceSymbol);
            foreach (var incProp in context.IncludedProperties)
            {
                if (parameters.Any(p => string.Equals(p.Declaration.Name, incProp, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var matched = sourceMembers.OfType<IPropertySymbol>()
                    .FirstOrDefault(m => string.Equals(m.Name, incProp, StringComparison.OrdinalIgnoreCase));

                if (matched != null)
                {
                    var (_, isTypeNullable) = matched.Type.UnwrapNullable();
                    var isNullable = matched.NullableAnnotation == NullableAnnotation.Annotated ||
                                     isTypeNullable ||
                                     nullableProperties.Contains(matched.Name);
                    var typeString = matched.Type.ToDisplayString(FullPropertyTypeFormat);
                    var xml = FormatXmlDocs(matched.GetDocumentationCommentXml());
                    parameters.Add(new ParameterData((matched.Name, typeString), isNullable, xml));
                }
                else if (ResolveSynthesizedMember(context.SourceSymbol, incProp, context.Compilation,
                             nullableProperties) is { } synth)
                {
                    parameters.Add(synth);
                }
            }
        }

        DtoData[] nestedDtosResult =
            context.IsRoot ? [.. context.Graph.GetCompletedDtos(context.SourceSymbol)] : [];

        var xmlDocsResult = ExtractSummary(methodXml) ??
                            FormatXmlDocs(context.SourceSymbol.GetDocumentationCommentXml());

        var (forwardMappings, diagnostics) = context.Directions.HasFlag(MapDirection.ToDto)
            ? ForwardMappingBuilder.BuildForwardMappings(context.SourceSymbol, parameters, context)
            : (new List<SourceMemberMap>(), new List<DtoDiagnostic>());

        return new DtoData(
            context.Namespace,
            context.DtoName,
            context.RawDtoName,
            context.ParentTypeDeclarations,
            context.Accessibility,
            xmlDocsResult,
            null,
            context.IsRecord,
            [],
            [.. parameters.Select(p => WithMaxLength(p, context.SourceSymbol))],
            nestedDtosResult,
            context.SourceSymbol.ToDisplayString(FullPropertyTypeFormat),
            context.SourceSymbol.Name,
            context.FactoryMethodName,
            canReconstruct ? [.. reconstructionArguments] : null,
            translatableLocaleType,
            directions: context.Directions,
            nameMatching: context.NameMatching,
            isSourceValueType: context.SourceSymbol.IsValueType,
            isSourceValueObject: ParameterHandlers.ParameterResolution.IsValueObjectType(context.SourceSymbol),
            forwardMappings: [.. forwardMappings],
            diagnostics: [.. diagnostics]
        );
    }

    private static string ToPascalCase(string input) =>
        string.IsNullOrEmpty(input) ? input : char.ToUpperInvariant(input[0]) + input.Substring(1);

    private static ParameterData ApplyNullable(ParameterData data, HashSet<string> nullableProperties)
    {
        var propertyName = ToPascalCase(data.Declaration.Name);
        if (!nullableProperties.Contains(propertyName)) return data;

        var type = data.Declaration.Type;
        if (!type.EndsWith("?")) type += "?";
        return data with { Declaration = (data.Declaration.Name, type), IsNullable = true };
    }

    private static FactoryArgument ApplyNullableToReconstruction(FactoryArgument reconstruction,
        HashSet<string> nullableProperties)
    {
        if (reconstruction.Kind == ReconstructKind.FlattenedValueObject) return reconstruction;
        if (reconstruction.DtoPropertyName is null) return reconstruction;
        if (reconstruction.IsNullable || !nullableProperties.Contains(reconstruction.DtoPropertyName))
            return reconstruction;

        return reconstruction with { IsNullable = true };
    }

    private static ParameterData[] GetCommonParameters(IEnumerable<DtoData> dtos)
    {
        var dtoArray = dtos as DtoData[] ?? [.. dtos];
        if (dtoArray.Length == 0) return [];

        return
        [
            .. dtoArray[0].Parameters.Where(p =>
                dtoArray.Skip(1).All(d => d.Parameters.Any(o => o.Declaration == p.Declaration))
            )
        ];
    }

    private static bool IsParameterExcluded(ITypeSymbol elementType, ITypeSymbol[]? excludedTypes)
    {
        if (excludedTypes is null || excludedTypes.Length == 0) return false;
        var (typeToCheck, _) = elementType.UnwrapNullable();
        return excludedTypes.Any(excludedType => SymbolEqualityComparer.Default.Equals(typeToCheck, excludedType));
    }

    private static List<IMethodSymbol> FindFactoryMethodsInDerivedTypes(INamedTypeSymbol symbol, string methodName,
        Compilation compilation)
    {
        var methods = new List<IMethodSymbol>();
        var allTypes = compilation.GetAllTypesInCompilation().ToArray();

        foreach (var derivedType in allTypes)
        {
            if (!derivedType.IsSymbolDerivedFrom(symbol)) continue;
            if (FindFactoryMethod(derivedType, methodName) is { } method) methods.Add(method);
        }

        return methods;
    }

    private static string? FormatXmlDocs(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;

        var lines = xml!.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var docLines = lines.Where(l => !l.TrimStart().StartsWith("<member") && !l.TrimStart().StartsWith("</member"));
        var formatted = string.Join("\n", docLines.Select(l => "/// " + l.TrimStart()));

        return string.IsNullOrWhiteSpace(formatted) ? null : formatted;
    }

    private static string? ExtractSummary(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;

        var match = Regex.Match(xml!, "<summary>(.*?)</summary>", RegexOptions.Singleline);
        if (!match.Success) return null;

        var content = match.Groups[1].Value.Trim();
        if (string.IsNullOrWhiteSpace(content)) return null;

        var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return $"/// <summary>\n{string.Join("\n", lines.Select(l => "/// " + l.Trim()))}\n/// </summary>";
    }

    /// <summary>
    /// Carries the length a string member is limited to in the source type over to the DTO member: a
    /// <c>const int Max{Name}Length</c> on the source type (or a base type), or <c>[MaxLength]</c>/<c>[StringLength]</c>
    /// on the source property of the same name.
    /// </summary>
    private static ParameterData WithMaxLength(ParameterData parameter, INamedTypeSymbol sourceSymbol)
    {
        if (parameter.MaxLength is not null || !IsString(parameter.Declaration.Type)) return parameter;

        var name = ToPascalCase(parameter.Declaration.Name);
        for (var type = sourceSymbol; type is not null; type = type.BaseType)
        {
            foreach (var member in type.GetMembers($"Max{name}Length"))
            {
                if (member is IFieldSymbol { IsConst: true, Type.SpecialType: SpecialType.System_Int32, ConstantValue: int max })
                    return parameter with { MaxLength = max };
            }

            foreach (var member in type.GetMembers(name))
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
                    return parameter with { MaxLength = length };
                }
            }
        }

        return parameter;
    }

    private static bool IsString(string type) =>
        type.TrimEnd('?') is "string" or "global::System.String" or "System.String";

    private static ParameterData? ResolveSynthesizedMember(
        INamedTypeSymbol sourceSymbol,
        string propName,
        Compilation? compilation,
        HashSet<string> nullableProperties)
    {
        for (var curr = sourceSymbol; curr != null; curr = curr.BaseType)
        {
            if (string.Equals(propName, "Id", StringComparison.OrdinalIgnoreCase) && IsEntityType(curr))
            {
                var idType = GetEntityIdType(curr, compilation);
                var isNullable = nullableProperties.Contains("Id");
                return new ParameterData(("Id", idType), isNullable, null);
            }

            if (string.Equals(propName, "CreatedAt", StringComparison.OrdinalIgnoreCase) &&
                curr.HasAnyMajaAttribute("AuditableAttribute"))
            {
                var isNullable = nullableProperties.Contains("CreatedAt");
                return new ParameterData(("CreatedAt", "global::System.DateTimeOffset"), isNullable, null);
            }

            if (string.Equals(propName, "UpdatedAt", StringComparison.OrdinalIgnoreCase) &&
                curr.HasAnyMajaAttribute("AuditableAttribute"))
            {
                var isNullable = nullableProperties.Contains("UpdatedAt");
                return new ParameterData(("UpdatedAt", "global::System.DateTimeOffset"), isNullable, null);
            }

            if (string.Equals(propName, "SortOrder", StringComparison.OrdinalIgnoreCase) &&
                curr.HasAnyMajaAttribute("SortableAttribute"))
            {
                var isNullable = nullableProperties.Contains("SortOrder");
                return new ParameterData(("SortOrder", "global::System.Int32"), isNullable, null);
            }

            if (string.Equals(propName, "IsDeleted", StringComparison.OrdinalIgnoreCase) &&
                curr.HasAnyMajaAttribute("SoftDeletableAttribute"))
            {
                var isNullable = nullableProperties.Contains("IsDeleted");
                return new ParameterData(("IsDeleted", "global::System.Boolean"), isNullable, null);
            }

            if (string.Equals(propName, "DeletedAt", StringComparison.OrdinalIgnoreCase) &&
                curr.HasAnyMajaAttribute("SoftDeletableAttribute"))
            {
                return new ParameterData(("DeletedAt", "global::System.DateTimeOffset?"), true, null);
            }
        }

        return null;
    }
}