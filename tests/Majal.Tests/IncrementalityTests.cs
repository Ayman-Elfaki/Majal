using System.Reflection;
using System.Runtime.CompilerServices;
using Majal.Common.Abstractions;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

/// <summary>
/// The generators must stay incremental: an edit that doesn't touch a target must not re-run its pipeline, and an
/// edit to one target must not re-run the others. That only holds while pipeline models are equatable and hold no
/// Roslyn objects.
/// </summary>
public sealed class IncrementalityTests
{
    private const string Customer = """
        using Majal;
        namespace Shop;

        [Entity, Aggregate, Auditable, SoftDeletable, Sortable, Translatable]
        public partial class Customer
        {
            [ScopeKey] public int Tenant { get; private set; }
            public Email? Email { get; set; }
        }

        [ValueObject<string>]
        public partial struct Email;
        """;

    private const string Order = """
        using Majal;
        namespace Shop;

        [Entity]
        public partial class Order
        {
            public Customer? Customer { get; set; }
        }
        """;

    [Fact]
    public void UnrelatedEdit_ReusesEveryStep()
    {
        var compilation = GeneratorHarness.Compile(Customer, Order);
        var driver = GeneratorHarness.CreateDriver(GeneratorHarness.CoreGenerators()).RunGenerators(compilation, TestContext.Current.CancellationToken);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Shop; public class Unrelated { }",
                new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken));
        var result = driver.RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult();

        AssertAllReused(result, TrackingNames.Extract, TrackingNames.Resolve);
        AssertOutputsReused(result);
    }

    [Fact]
    public void EditToOneEntity_LeavesTheOtherAlone()
    {
        var compilation = GeneratorHarness.Compile(Customer, Order);
        var driver = GeneratorHarness.CreateDriver(GeneratorHarness.CoreGenerators()).RunGenerators(compilation, TestContext.Current.CancellationToken);

        var orderTree = compilation.SyntaxTrees.Single(t => t.ToString().Contains("class Order"));
        var edited = compilation.ReplaceSyntaxTree(orderTree, CSharpSyntaxTree.ParseText(
            Order.Replace("public Customer? Customer", "public Customer? Buyer { get; set; }\n    public Customer? Customer"),
            new CSharpParseOptions(LanguageVersion.Preview), path: orderTree.FilePath, cancellationToken: TestContext.Current.CancellationToken));

        var entity = driver.RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult().Results
            .Single(r => r.Generator.GetGeneratorType().Name == "DomainEntityGenerator");

        var resolved = entity.TrackedSteps[TrackingNames.Resolve]
            .SelectMany(s => s.Outputs)
            .Where(o => o.Value is Extracted<Majal.Generators.Domain.DomainEntityGenerator.DomainEntityModel> { Model: not null })
            .ToDictionary(
                o => ((Extracted<Majal.Generators.Domain.DomainEntityGenerator.DomainEntityModel>)o.Value).Model!.Value.Shape.Name,
                o => o.Reason);

        Assert.Equal(IncrementalStepRunReason.Cached, resolved["Customer"]);
        Assert.True(resolved["Order"] is IncrementalStepRunReason.Modified, resolved["Order"].ToString());
    }

    [Fact]
    public void PipelineModels_HoldNoRoslynObjects()
    {
        Type[] forbidden = [typeof(ISymbol), typeof(Compilation), typeof(SyntaxNode), typeof(SyntaxTree),
            typeof(SemanticModel), typeof(Location), typeof(AttributeData)];

        var modelTypes = typeof(Majal.Generators.Domain.DomainEntityGenerator).Assembly.GetTypes()
            .Concat(typeof(TypeShape).Assembly.GetTypes())
            .Concat(typeof(Majal.Generators.Registration.MajalAssemblyRegistrationGenerator).Assembly.GetTypes())
            .Where(t => t.Name.EndsWith("Facts", StringComparison.Ordinal) ||
                        t.Name.EndsWith("Model", StringComparison.Ordinal) ||
                        t.Name.EndsWith("Data", StringComparison.Ordinal) ||
                        t.Name.EndsWith("Options", StringComparison.Ordinal) ||
                        t.Name.EndsWith("Plan", StringComparison.Ordinal) ||
                        t.Name.EndsWith("Declaration", StringComparison.Ordinal) ||
                        t.Name.EndsWith("Unit", StringComparison.Ordinal) ||
                        t.Name.EndsWith("Result", StringComparison.Ordinal) ||
                        t == typeof(TypeShape) || t == typeof(DiagnosticInfo))
            .Where(t => t.IsValueType || t.GetCustomAttribute<CompilerGeneratedAttribute>() is null);

        var offenders = new List<string>();
        foreach (var type in modelTypes) Walk(type, type.Name, new HashSet<Type>());

        Assert.Empty(offenders);

        void Walk(Type type, string path, HashSet<Type> seen)
        {
            if (!seen.Add(type)) return;
            if (forbidden.Any(f => f.IsAssignableFrom(type))) offenders.Add(path);
            if (type.IsGenericType)
                foreach (var argument in type.GetGenericArguments()) Walk(argument, $"{path}<{argument.Name}>", seen);
            if (type.Namespace?.StartsWith("Majal", StringComparison.Ordinal) != true) return;

            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                Walk(field.FieldType, $"{path}.{field.Name}", seen);
        }
    }

    [Fact]
    public void EfCoreGenerators_UnrelatedEdit_ReusesTrackedSteps()
    {
        const string source =
            """
            using System.Threading;
            using System.Threading.Tasks;
            using Majal;
            namespace Shop;

            [ValueObject<string>]
            public partial struct Sku;

            public sealed record OrderPlaced : IDomainEvent;

            public sealed class OrderPlacedReaction : IDomainEventReaction<OrderPlaced>
            {
                public Task ReactAsync(OrderPlaced domainEvent, CancellationToken cancellationToken = default)
                    => Task.CompletedTask;
            }
            """;

        IIncrementalGenerator[] generators =
        [
            new Majal.Generators.ValueObjects.ValueObjectEfCoreGenerator(),
            new Majal.Generators.Registration.MajalAssemblyRegistrationGenerator()
        ];

        var compilation = GeneratorHarness.Compile(source);
        var driver = GeneratorHarness.CreateDriver(generators).RunGenerators(compilation, TestContext.Current.CancellationToken);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Shop; public class Unrelated { }",
                new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken));
        var result = driver.RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult();

        AssertAllReused(result, TrackingNames.Extract);
    }

    [Fact]
    public void ModuleSchemaGenerator_UnrelatedEdit_ReusesOutputs()
    {
        const string source = """
            using Majal;
            namespace Shop.Catalog;
            [Module(Schema = "catalog")]
            public static class CatalogModule { }
            """;

        var compilation = GeneratorHarness.Compile(source);
        var driver = GeneratorHarness.CreateDriver(new Majal.Generators.Modules.ModuleSchemaGenerator())
            .RunGenerators(compilation, TestContext.Current.CancellationToken);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Shop; public class Unrelated { }",
                new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken));
        var result = driver.RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult();

        AssertAllReused(result, TrackingNames.Extract, TrackingNames.Options);
        AssertOutputsReused(result);
    }

    [Fact]
    public void ServiceRegistration_UnrelatedEdit_ReusesExtract()
    {
        const string source = """
            using Majal;
            namespace Shop;
            [Scoped]
            public sealed class SampleService { }
            """;

        var compilation = GeneratorHarness.Compile(source);
        var driver = GeneratorHarness.CreateDriver(new Majal.Generators.Registration.MajalAssemblyRegistrationGenerator())
            .RunGenerators(compilation, TestContext.Current.CancellationToken);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Shop; public class Unrelated { }",
                new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken));
        var result = driver.RunGenerators(edited, TestContext.Current.CancellationToken).GetRunResult();

        AssertAllReused(result, TrackingNames.Extract);
    }

    private static void AssertAllReused(GeneratorDriverRunResult result, params string[] steps)
    {
        var notReused = result.Results
            .SelectMany(r => r.TrackedSteps.Where(s => steps.Contains(s.Key))
                .SelectMany(s => s.Value.SelectMany(step => step.Outputs)
                    .Where(o => o.Reason is not (IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged))
                    .Select(o => $"{r.Generator.GetGeneratorType().Name}.{s.Key}: {o.Reason}")))
            .ToList();

        Assert.Empty(notReused);
    }

    private static void AssertOutputsReused(GeneratorDriverRunResult result)
    {
        var regenerated = result.Results
            .SelectMany(r => r.TrackedOutputSteps.SelectMany(s => s.Value.SelectMany(step => step.Outputs)
                .Where(o => o.Reason is not (IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged))
                .Select(o => $"{r.Generator.GetGeneratorType().Name}: {o.Reason}")))
            .ToList();

        Assert.Empty(regenerated);
    }
}
