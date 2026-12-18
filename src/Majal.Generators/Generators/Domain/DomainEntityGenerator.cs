using System.Runtime.CompilerServices;
using System.Text;
using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Majal.Generators.Translatables;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.Domain;

/// <summary>
/// Unified incremental generator for <c>[Entity]</c>, <c>[Aggregate]</c>, <c>[Auditable]</c>, <c>[SoftDeletable]</c>,
/// <c>[Sortable]</c>, <c>[Timeline]</c>, <c>[Translatable]</c>, and derived entity foreign keys, emitting one
/// consolidated <c>{HintName}.Majal.g.cs</c> per type. Also emits assembly-level <c>[TranslatableOptions]</c> helpers.
/// </summary>
[Generator]
public sealed class DomainEntityGenerator : IIncrementalGenerator
{
    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string Suffix = "Majal";

    /// <param name="UsesDefaultIdType">The target's id type is the assembly default, resolved from options.</param>
    public readonly record struct ForeignKeyData(
        string Name,
        string Type,
        string NavigationPropertyName,
        bool IsNullable,
        bool IsValueType,
        bool UsesDefaultIdType);

    public readonly record struct EntityTraitFacts(
        string? IdType,
        bool HasConstructor,
        bool DeclaresId,
        bool? ExplicitGenerateForeignKeys,
        EquatableList<ForeignKeyData> ForeignKeys);

    public readonly record struct EntityTraitModel(
        string IdType,
        string? IdInitializer,
        bool EmitId,
        bool EmitConstructor,
        EquatableList<ForeignKeyData> ForeignKeys);

    public readonly record struct AggregateTraitFacts(string? DomainEventType);

    public readonly record struct AggregateTraitModel(string DomainEventType);

    public readonly record struct TranslatableTraitFacts(string? LocaleType);

    public readonly record struct TranslatableTraitModel(string LocaleType);

    public readonly record struct DomainEntityFacts(
        TypeShape Shape,
        EntityTraitFacts? Entity,
        AggregateTraitFacts? Aggregate,
        bool IsAuditable,
        bool IsSoftDeletable,
        bool IsSortable,
        bool IsTimeline,
        TranslatableTraitFacts? Translatable,
        EquatableList<ForeignKeyData> DerivedForeignKeys,
        bool? DerivedExplicitGenerateForeignKeys);

    public readonly record struct DomainEntityOptions(
        EntityOptions Entity,
        AggregateOptions Aggregate,
        string? DefaultLocaleType);

    public readonly record struct DomainEntityModel(
        TypeShape Shape,
        EntityTraitModel? Entity,
        AggregateTraitModel? Aggregate,
        bool IsAuditable,
        bool IsSoftDeletable,
        bool IsSortable,
        bool IsTimeline,
        TranslatableTraitModel? Translatable,
        EquatableList<ForeignKeyData> DerivedForeignKeys)
    {
        public bool HasOutput =>
            Entity is not null ||
            Aggregate is not null ||
            IsAuditable ||
            IsSoftDeletable ||
            IsSortable ||
            IsTimeline ||
            Translatable is not null ||
            DerivedForeignKeys.Count > 0;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var options = MajalOptions.Provider(context)
            .Select(static (o, _) => new DomainEntityOptions(o.Entity, o.Aggregate, o.Translatable.DefaultLocaleType))
            .WithTrackingName(TrackingNames.Options);

        var models = context.SyntaxProvider
            .CreateSyntaxProvider(IsDomainEntityCandidate, Extract)
            .Where(static x => x is not null)
            .Select(static (x, _) => x!.Value)
            .WithTrackingName(TrackingNames.Extract)
            .Combine(options)
            .Select(static (pair, _) => Resolve(pair.Left, pair.Right))
            .WithTrackingName(TrackingNames.Resolve);

        context.RegisterSourceOutput(models, static (spc, extracted) => Emit(spc, extracted));

        var translatableOptions = MajalOptions.Provider(context)
            .Select(static (o, _) => o.Translatable)
            .WithTrackingName(TrackingNames.Options);

        context.RegisterSourceOutput(translatableOptions, static (productionContext, translatable) =>
        {
            if (translatable.SupportedLocales is not { Count: > 0 } locales) return;

            var ns = !string.IsNullOrWhiteSpace(translatable.Namespace)
                ? translatable.Namespace!
                : AttributeNamespace;

            var template = new TranslatableExtensionsTemplate
            {
                Namespace = ns,
                Locales = [.. locales],
                LocaleType = translatable.DefaultLocaleType ?? "string"
            };
            productionContext.AddSource("TranslatableExtensions.g.cs",
                SourceText.From(template.TransformText(), Encoding.UTF8));

            if (!translatable.GenerateLocalizedText) return;

            var localizedText = new LocalizedTextTemplate
            {
                Namespace = ns,
                Locales = [.. locales],
                RequiredTextException = translatable.RequiredTextException ?? "global::Majal.DomainException"
            };
            productionContext.AddSource("LocalizedText.g.cs",
                SourceText.From(localizedText.TransformText(), Encoding.UTF8));
        });
    }

    private static bool IsDomainEntityCandidate(SyntaxNode node, CancellationToken _) =>
        node switch
        {
            ClassDeclarationSyntax c => c.AttributeLists.Count > 0 ||
                                        (c.BaseList is { Types.Count: > 0 } && c.Modifiers.Any(SyntaxKind.PartialKeyword)),
            RecordDeclarationSyntax r => r.AttributeLists.Count > 0,
            _ => false
        };

    private static Extracted<DomainEntityFacts>? Extract(GeneratorSyntaxContext context, CancellationToken ct)
    {
        if (context.SemanticModel.GetDeclaredSymbol(context.Node, ct) is not INamedTypeSymbol symbol)
            return null;

        // Process a partial type only once, from its first declaration matching the candidate predicate.
        var first = symbol.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax(ct))
            .FirstOrDefault(s => IsDomainEntityCandidate(s, ct));
        if (first is null || first != context.Node)
            return null;

        var traits = DomainTraitReader.Read(symbol) & DomainTraits.ClassLevelTraits;
        if (traits == DomainTraits.None)
            return ExtractDerived(symbol, ct);

        var hasEntityOrAggregate = (traits & DomainTraits.EntityOrAggregate) != 0;
        var hasTimeline = (traits & DomainTraits.Timeline) != 0;

        // Traits such as [Auditable] without [Entity]/[Aggregate] are reported by MJ001; nothing is generated unless [Timeline] is present.
        if (!hasEntityOrAggregate && !hasTimeline)
            return null;

        var primaryAttribute = (traits & DomainTraits.Entity) != 0 ? "Entity"
            : (traits & DomainTraits.Aggregate) != 0 ? "Aggregate"
            : "Timeline";

        if (symbol.IsRecord)
            return Extracted<DomainEntityFacts>.Report(
                DiagnosticInfo.Create(MajalDiagnostics.RecordNotSupported, symbol, symbol.Name, primaryAttribute));

        if (PartialDeclarations.FindNonPartial(symbol, ct) is { } nonPartial)
            return Extracted<DomainEntityFacts>.Report(
                DiagnosticInfo.Create(MajalDiagnostics.TypeMustBePartial, nonPartial, nonPartial.Name, primaryAttribute));

        var shape = TypeShape.From(symbol);
        EntityTraitFacts? entityFacts = null;
        AggregateTraitFacts? aggregateFacts = null;
        TranslatableTraitFacts? translatableFacts = null;

        if (hasEntityOrAggregate)
        {
            var entityAttr = DomainTraitReader.GetAttribute(symbol, DomainTraits.Entity);
            var memberNames = new HashSet<string>(symbol.GetMembers().Select(m => m.Name), StringComparer.Ordinal);

            entityFacts = new EntityTraitFacts(
                entityAttr is null ? null : DomainTraitReader.TypeArgument(entityAttr)?.ToFullyQualifiedName(),
                HasConstructor: symbol.Constructors.Any(c => !c.IsImplicitlyDeclared),
                DeclaresId: memberNames.Contains("Id"),
                entityAttr is null ? null : ExplicitGenerateForeignKeys(entityAttr),
                new EquatableList<ForeignKeyData>(CollectForeignKeys(symbol, memberNames)));

            if ((traits & DomainTraits.Aggregate) != 0)
            {
                var aggregateAttr = DomainTraitReader.GetAttribute(symbol, DomainTraits.Aggregate);
                aggregateFacts = new AggregateTraitFacts(
                    DomainTraitReader.TypeArgument(aggregateAttr)?.ToFullyQualifiedName());
            }

            if ((traits & DomainTraits.Translatable) != 0)
            {
                var translatableAttr = DomainTraitReader.GetAttribute(symbol, DomainTraits.Translatable);
                translatableFacts = new TranslatableTraitFacts(
                    DomainTraitReader.TypeArgument(translatableAttr)?.ToFullyQualifiedName());
            }
        }

        return new DomainEntityFacts(
            shape,
            entityFacts,
            aggregateFacts,
            IsAuditable: hasEntityOrAggregate && (traits & DomainTraits.Auditable) != 0,
            IsSoftDeletable: hasEntityOrAggregate && (traits & DomainTraits.SoftDeletable) != 0,
            IsSortable: hasEntityOrAggregate && (traits & DomainTraits.Sortable) != 0,
            IsTimeline: hasTimeline,
            translatableFacts,
            new EquatableList<ForeignKeyData>([]),
            DerivedExplicitGenerateForeignKeys: null);
    }

    private static Extracted<DomainEntityFacts>? ExtractDerived(INamedTypeSymbol symbol, CancellationToken ct)
    {
        if (symbol.IsRecord) return null;
        if (symbol.BaseType is not { } baseType ||
            DomainTraitReader.FindInHierarchy(baseType, DomainTraits.EntityOrAggregate) is not { } root)
            return null;

        // MJ007 covers non-partial declarations; there is nothing to generate into.
        if (PartialDeclarations.FindNonPartial(symbol, ct) is not null) return null;

        var memberNames = new HashSet<string>(StringComparer.Ordinal);
        for (var current = symbol; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers()) memberNames.Add(member.Name);
        }

        var foreignKeys = CollectForeignKeys(symbol, memberNames);
        if (foreignKeys.Length == 0) return null;

        return new DomainEntityFacts(
            TypeShape.From(symbol),
            Entity: null,
            Aggregate: null,
            IsAuditable: false,
            IsSoftDeletable: false,
            IsSortable: false,
            IsTimeline: false,
            Translatable: null,
            new EquatableList<ForeignKeyData>(foreignKeys),
            ExplicitGenerateForeignKeys(DomainTraitReader.GetAttribute(root, DomainTraits.Entity)));
    }

    private static Extracted<DomainEntityModel> Resolve(Extracted<DomainEntityFacts> extracted, DomainEntityOptions options)
    {
        if (extracted.Model is not { } facts)
            return new Extracted<DomainEntityModel>(null, extracted.Diagnostics);

        EntityTraitModel? entityModel = null;
        if (facts.Entity is { } e)
        {
            var idType = e.IdType ?? options.Entity.DefaultIdType;
            entityModel = new EntityTraitModel(
                idType,
                IdInitializerFor(idType, options.Entity.SupportsGuidVersion7),
                EmitId: !e.DeclaresId,
                EmitConstructor: !e.HasConstructor,
                ResolveForeignKeys(e.ForeignKeys, e.ExplicitGenerateForeignKeys ?? options.Entity.GenerateForeignKeys, options.Entity));
        }

        AggregateTraitModel? aggregateModel = facts.Aggregate is { } a
            ? new AggregateTraitModel(a.DomainEventType ?? options.Aggregate.DefaultDomainEventType)
            : null;

        TranslatableTraitModel? translatableModel = facts.Translatable is { } t
            ? new TranslatableTraitModel(t.LocaleType ?? options.DefaultLocaleType ?? "string")
            : null;

        var derivedForeignKeys = facts.DerivedForeignKeys.Count > 0
            ? ResolveForeignKeys(facts.DerivedForeignKeys, facts.DerivedExplicitGenerateForeignKeys ?? options.Entity.GenerateForeignKeys, options.Entity)
            : new EquatableList<ForeignKeyData>([]);

        var model = new DomainEntityModel(
            facts.Shape,
            entityModel,
            aggregateModel,
            facts.IsAuditable,
            facts.IsSoftDeletable,
            facts.IsSortable,
            facts.IsTimeline,
            translatableModel,
            derivedForeignKeys);

        return new Extracted<DomainEntityModel>(model, extracted.Diagnostics);
    }

    private static void Emit(SourceProductionContext context, Extracted<DomainEntityModel> extracted)
    {
        foreach (var diagnostic in extracted.Diagnostics)
            context.ReportDiagnostic(diagnostic.ToDiagnostic());

        if (extracted.Model is not { HasOutput: true } model)
            return;

        FeaturePipeline.AddSource(context, $"{model.Shape.HintName}.{Suffix}",
            new DomainEntityTemplate(model).TransformText());
    }

    private static string? IdInitializerFor(string idType, bool supportsGuidVersion7)
    {
        if (idType != "global::System.Guid") return null;
        return supportsGuidVersion7 ? "global::System.Guid.CreateVersion7()" : "global::System.Guid.NewGuid()";
    }

    private static EquatableList<ForeignKeyData> ResolveForeignKeys(
        EquatableList<ForeignKeyData> foreignKeys, bool generateForeignKeys, EntityOptions options)
    {
        if (!generateForeignKeys) return new EquatableList<ForeignKeyData>([]);

        return new EquatableList<ForeignKeyData>(foreignKeys.Select(fk => fk.UsesDefaultIdType
            ? fk with
            {
                Type = fk.IsNullable ? $"{options.DefaultIdType}?" : options.DefaultIdType,
                IsValueType = options.IsDefaultIdTypeValueType
            }
            : fk));
    }

    private static bool? ExplicitGenerateForeignKeys(AttributeData? attribute)
    {
        if (attribute is null) return null;

        foreach (var argument in attribute.NamedArguments)
        {
            if (argument is { Key: nameof(EntityAttribute.GenerateForeignKeys), Value.Value: bool value })
                return value;
        }

        return null;
    }

    private static ForeignKeyData[] CollectForeignKeys(INamedTypeSymbol classSymbol, HashSet<string> memberNames)
    {
        var foreignKeys = new List<ForeignKeyData>();

        foreach (var property in classSymbol.GetMembers().OfType<IPropertySymbol>())
        {
            if (property.IsStatic || property.IsIndexer) continue;
            if (property.DeclaredAccessibility != Accessibility.Public) continue;
            if (property.GetMethod is null || property.SetMethod is null) continue;
            if (property.GetAttributes().Any(a => a.AttributeClass?.Name is "NotMappedAttribute" or "NotMapped"))
                continue;

            if (property.Type.GetCollectionInfo().IsCollection) continue;

            var (unwrappedType, isNullable) = property.Type.UnwrapNullable();
            if (unwrappedType is not INamedTypeSymbol target) continue;

            var targetRoot = DomainTraitReader.FindInHierarchy(target, DomainTraits.EntityOrAggregate);
            var entityInterface = target.AllInterfaces.FirstOrDefault(i =>
                i.MetadataName == "IEntity`1" && i.ContainingNamespace.Name == KnownAttributes.Namespace);

            var isEntity = targetRoot is not null || entityInterface is not null ||
                           target.AllInterfaces.Any(i => i.MetadataName == "IEntity" && i.ContainingNamespace.Name == KnownAttributes.Namespace) ||
                           (DomainTraitReader.Read(target) & DomainTraits.Aggregate) != 0;
            if (!isEntity) continue;

            var fkName = $"{property.Name}Id";
            if (memberNames.Contains(fkName) || foreignKeys.Any(fk => fk.Name == fkName)) continue;

            var idSource = targetRoot ?? target;
            ITypeSymbol? idType =
                DomainTraitReader.TypeArgument(DomainTraitReader.GetAttribute(idSource, DomainTraits.Entity)) ??
                (entityInterface is { TypeArguments.Length: > 0 } ? entityInterface.TypeArguments[0] : null) ??
                idSource.GetMembers("Id").OfType<IPropertySymbol>().FirstOrDefault()?.Type;

            var typeName = idType?.ToFullyQualifiedName() ?? MajalOptions.DefaultIdType;

            foreignKeys.Add(new ForeignKeyData(
                fkName,
                isNullable && !typeName.EndsWith("?", StringComparison.Ordinal) ? $"{typeName}?" : typeName,
                property.Name,
                isNullable,
                idType?.IsValueType ?? true,
                UsesDefaultIdType: idType is null));
        }

        return [.. foreignKeys];
    }
}
