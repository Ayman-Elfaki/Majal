using Majal.Common.Abstractions;
using Majal.Common.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majal.Generators.Entities;

/// <summary>
/// Implements <c>IEntity&lt;TId&gt;</c>, identity equality and foreign keys on <c>[Entity]</c> classes, and foreign
/// keys on partial classes derived from an entity.
/// </summary>
[Generator]
public sealed class EntityGenerator : IIncrementalGenerator
{
    /// <param name="UsesDefaultIdType">The target's id type is the assembly default, resolved from options.</param>
    public readonly record struct ForeignKeyData(
        string Name,
        string Type,
        string NavigationPropertyName,
        bool IsNullable,
        bool IsValueType,
        bool UsesDefaultIdType);

    /// <param name="IdType">From <c>[Entity&lt;TId&gt;]</c>; null to use the assembly default.</param>
    public readonly record struct EntityFacts(
        TypeShape Shape,
        string? IdType,
        bool HasConstructor,
        bool DeclaresId,
        bool? ExplicitGenerateForeignKeys,
        EquatableList<ForeignKeyData> ForeignKeys);

    public readonly record struct EntityModel(
        TypeShape Shape,
        string IdType,
        string? IdInitializer,
        bool EmitId,
        bool EmitConstructor,
        EquatableList<ForeignKeyData> ForeignKeys);

    /// <summary>A class derived from an entity, without its own <c>[Entity]</c>: only foreign keys are generated.</summary>
    public readonly record struct DerivedEntityFacts(
        TypeShape Shape,
        bool? ExplicitGenerateForeignKeys,
        EquatableList<ForeignKeyData> ForeignKeys);

    public readonly record struct DerivedEntityModel(TypeShape Shape, EquatableList<ForeignKeyData> ForeignKeys);

    public const string AttributeNamespace = KnownAttributes.Namespace;
    public const string EntityAttributeName = nameof(EntityAttribute);
    public const string Suffix = "Entity";

    public static readonly Feature<EntityFacts, EntityOptions, EntityModel> Feature = new()
    {
        Attributes =
        [
            KnownAttributes.Entity, KnownAttributes.EntityOfT,
            KnownAttributes.Aggregate, KnownAttributes.AggregateOfT
        ],
        Suffix = Suffix,
        Predicate = FeaturePipeline.IsClass,
        Extract = Extract,
        Options = static o => o.Entity,
        Resolve = Resolve,
        Shape = static model => model.Shape,
        Render = static model => new EntityTemplate(model).TransformText()
    };

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.Register(Feature);

        var options = MajalOptions.Provider(context).Select(static (o, _) => o.Entity);

        var derived = context.SyntaxProvider
            .CreateSyntaxProvider(IsDerivedEntityCandidate, ExtractDerived)
            .Where(static facts => facts is not null)
            .Select(static (facts, _) => facts!.Value)
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Extract)
            .Combine(options)
            .Select(static (pair, _) => ResolveDerived(pair.Left, pair.Right))
            .Where(static model => model.ForeignKeys.Count > 0)
            .WithTrackingName(System.Runtime.CompilerServices.TrackingNames.Resolve);

        context.RegisterSourceOutput(derived, static (spc, model) =>
            FeaturePipeline.AddSource(spc, $"{model.Shape.HintName}.{Suffix}",
                new DerivedEntityTemplate(model).TransformText()));
    }

    private static Extracted<EntityFacts> Extract(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol targetSymbol) return Extracted<EntityFacts>.Skip;

        var attribute = context.Attributes.FirstOrDefault();
        var isAggregate = DomainTraitReader.TraitOf(attribute?.AttributeClass) == DomainTraits.Aggregate;
        if (isAggregate && (DomainTraitReader.Read(targetSymbol) & DomainTraits.Entity) != 0)
            return Extracted<EntityFacts>.Skip;

        var (symbol, problem) = Targets.Check(context, isAggregate ? "Aggregate" : "Entity", allowRecords: false, ct);
        if (problem is { } p) return Extracted<EntityFacts>.Report(p);
        if (symbol is null) return Extracted<EntityFacts>.Skip;

        var memberNames = new HashSet<string>(symbol.GetMembers().Select(m => m.Name), StringComparer.Ordinal);

        return new EntityFacts(
            TypeShape.From(symbol),
            isAggregate ? null : DomainTraitReader.TypeArgument(attribute)?.ToFullyQualifiedName(),
            HasConstructor: symbol.Constructors.Any(c => !c.IsImplicitlyDeclared),
            DeclaresId: memberNames.Contains("Id"),
            isAggregate ? null : ExplicitGenerateForeignKeys(attribute),
            new EquatableList<ForeignKeyData>(CollectForeignKeys(symbol, memberNames)));
    }

    private static Extracted<EntityModel> Resolve(EntityFacts facts, EntityOptions options)
    {
        var idType = facts.IdType ?? options.DefaultIdType;
        return new EntityModel(
            facts.Shape,
            idType,
            IdInitializerFor(idType, options.SupportsGuidVersion7),
            EmitId: !facts.DeclaresId,
            EmitConstructor: !facts.HasConstructor,
            ResolveForeignKeys(facts.ForeignKeys, facts.ExplicitGenerateForeignKeys ?? options.GenerateForeignKeys,
                options));
    }

    private static DerivedEntityModel ResolveDerived(DerivedEntityFacts facts, EntityOptions options) =>
        new(facts.Shape, ResolveForeignKeys(facts.ForeignKeys,
            facts.ExplicitGenerateForeignKeys ?? options.GenerateForeignKeys, options));

    /// <summary>
    /// Guid ids are assigned in code when the entity is created, time-ordered (UUID v7) where the target framework
    /// supports it, so they index well and can break ties in keyset pagination. Other id types are left to the
    /// database.
    /// </summary>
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

    /// <summary>Cheap syntactic filter: a partial class with a base list, and no attributes of its own to rule out.</summary>
    private static bool IsDerivedEntityCandidate(SyntaxNode node, CancellationToken ct) =>
        node is ClassDeclarationSyntax { BaseList.Types.Count: > 0 } declaration &&
        declaration.Modifiers.Any(SyntaxKind.PartialKeyword);

    private static DerivedEntityFacts? ExtractDerived(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var declaration = (ClassDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(declaration, ct) is not { } symbol) return null;

        // Process a partial class only once, from its first declaration that declares a base list.
        var firstWithBase = symbol.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax(ct))
            .OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(c => c.BaseList is { Types.Count: > 0 });
        if (firstWithBase is null || firstWithBase != declaration)
            return null;

        // Types with their own entity or aggregate attribute are handled by the main pipeline.
        if ((DomainTraitReader.Read(symbol) & DomainTraits.EntityOrAggregate) != 0) return null;

        if (symbol.BaseType is not { } baseType ||
            DomainTraitReader.FindInHierarchy(baseType, DomainTraits.EntityOrAggregate) is not { } root)
            return null;

        // MJ007 covers non-partial declarations; there is nothing to generate into.
        if (PartialDeclarations.FindNonPartial(symbol, ct) is not null) return null;

        // Members declared by this type and by any ancestor must not be duplicated.
        var memberNames = new HashSet<string>(StringComparer.Ordinal);
        for (var current = symbol; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers()) memberNames.Add(member.Name);
        }

        var foreignKeys = CollectForeignKeys(symbol, memberNames);
        if (foreignKeys.Length == 0) return null;

        return new DerivedEntityFacts(
            TypeShape.From(symbol),
            ExplicitGenerateForeignKeys(DomainTraitReader.GetAttribute(root, DomainTraits.Entity)),
            new EquatableList<ForeignKeyData>(foreignKeys));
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

            // The target itself or the ancestor marked as an entity or aggregate, so derived types are valid navigation targets.
            var targetRoot = DomainTraitReader.FindInHierarchy(target, DomainTraits.EntityOrAggregate);
            var entityInterface = target.AllInterfaces.FirstOrDefault(i =>
                i.MetadataName == "IEntity`1" && i.ContainingNamespace.Name == KnownAttributes.Namespace);

            var isEntity = targetRoot is not null || entityInterface is not null ||
                           target.AllInterfaces.Any(i => i.MetadataName == "IEntity") ||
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
