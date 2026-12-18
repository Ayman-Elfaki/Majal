using Majal.Generators.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

public class AggregateGeneratorUnitTest
{
    private const string EntitiesNamespace = DomainEntityGenerator.AttributeNamespace;
    private const string AggregatesNamespace = DomainEntityGenerator.AttributeNamespace;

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

        var driver = CSharpGeneratorDriver.Create(new DomainEntityGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))?
            .ToString();

        Assert.NotNull(generated);
        Assert.Contains("partial class AggregateEntity :", generated);
        Assert.Contains($"global::{AggregatesNamespace}.IAggregate<object>", generated);
        Assert.Contains("public global::System.Collections.Generic.IReadOnlyCollection<object> DomainEvents => _domainEvents;", generated);
        Assert.Contains("public global::System.Collections.Generic.IReadOnlyList<object> DequeueDomainEvents()", generated);
        Assert.Contains("protected void Raise(object domainEvent)", generated);
        Assert.Contains("protected void Touch()", generated);
        Assert.Contains("public global::System.UInt32 Version { get; private set; }", generated);
        Assert.Single(runResult.GeneratedTrees, t => t.FilePath.EndsWith(".Majal.g.cs", StringComparison.Ordinal));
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

        var driver = CSharpGeneratorDriver.Create(new DomainEntityGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .SingleOrDefault(t => t.FilePath.EndsWith(".Majal.g.cs", StringComparison.Ordinal))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("global::Majal.IEntity<global::System.Guid>", generated);
        Assert.Contains("global::Majal.IAggregate<global::Majal.IDomainEvent>", generated);
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);

        PortableExecutableReference[] references =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(DomainEntityGenerator).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(AggregateAttribute<>).Assembly.Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
        ];

        return CSharpCompilation.Create("Test", [syntaxTree], references);
    }
}