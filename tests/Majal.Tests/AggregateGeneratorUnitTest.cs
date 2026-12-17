using Majal.Generators.Aggregates;
using Majal.Generators.Entities;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

public class AggregateGeneratorUnitTest
{
    private const string EntitiesNamespace = EntityGenerator.AttributeNamespace;
    private const string AggregatesNamespace = AggregateGenerator.AttributeNamespace;

    [Fact]
    public void GeneratesAggregateEntity()
    {
        const string source =
            $"""
             using {EntitiesNamespace};
             using {AggregatesNamespace};

             [Entity<int>]
             [Aggregate<object>]
             partial class AggregateEntity;
             """;


        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new AggregateGenerator(), new EntityGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Aggregate.g.cs", StringComparison.OrdinalIgnoreCase))?
            .ToString();


        string[] markers =
        [
            $"global::{AggregatesNamespace}.IAggregate<object>",
        ];

        var classDefinition = $"partial class AggregateEntity : {string.Join(", ", markers)}";

        Assert.NotNull(generated);
        Assert.Contains(classDefinition, generated);
        Assert.Contains("public global::System.Collections.Generic.IReadOnlyCollection<object> DomainEvents => _domainEvents;", generated);
        Assert.Contains("public global::System.Collections.Generic.IReadOnlyList<object> DequeueDomainEvents()", generated);
        Assert.Contains("protected void Raise(object domainEvent)", generated);
        Assert.Contains("protected void Touch()", generated);
        Assert.Contains("public global::System.UInt32 Version { get; private set; }", generated);
        Assert.Single(runResult.GeneratedTrees, t => t.FilePath.EndsWith(".Entity.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void GeneratesEntityAndAggregate_WhenOnlyAggregateIsApplied()
    {
        const string source =
            $"""
             using {AggregatesNamespace};

             [Aggregate]
             partial class StandaloneAggregate;
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new AggregateGenerator(), new EntityGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var entityGenerated = runResult.GeneratedTrees
            .SingleOrDefault(t => t.FilePath.EndsWith(".Entity.g.cs", StringComparison.Ordinal))
            ?.ToString();
        var aggregateGenerated = runResult.GeneratedTrees
            .SingleOrDefault(t => t.FilePath.EndsWith(".Aggregate.g.cs", StringComparison.Ordinal))
            ?.ToString();

        Assert.NotNull(entityGenerated);
        Assert.Contains("partial class StandaloneAggregate : global::Majal.IEntity<global::System.Guid>", entityGenerated);
        Assert.NotNull(aggregateGenerated);
        Assert.Contains("partial class StandaloneAggregate : global::Majal.IAggregate<global::Majal.IDomainEvent>", aggregateGenerated);
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);

        PortableExecutableReference[] references =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(AggregateGenerator).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(AggregateAttribute<>).Assembly.Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
        ];

        return CSharpCompilation.Create("Test", [syntaxTree], references);
    }
}