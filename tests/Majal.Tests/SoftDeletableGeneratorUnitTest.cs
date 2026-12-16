using Majal.Generators.SoftDeletables;
using Majal.Generators.Entities;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

public class SoftDeletableGeneratorUnitTest
{
    private const string Namespace = SoftDeletableGenerator.AttributeNamespace;

    [Fact]
    public void GeneratesSoftDeletableEntity()
    {
        const string source =
            $"""
             using {Namespace};

             [Entity<int>]
             [SoftDeletable]
             public partial class SoftDeletableEntity;
             """;

        var compilation = CreateCompilation(source);


        var driver = CSharpGeneratorDriver.Create(new SoftDeletableGenerator(), new EntityGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("SoftDeletable.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        string[] markers =
        [
            $"global::{Namespace}.ISoftDeletable"
        ];

        var classDefinition = $"public partial class SoftDeletableEntity : {string.Join(", ", markers)}";

        Assert.NotNull(generated);
        Assert.Contains(classDefinition, generated);
        Assert.Contains("public global::System.DateTimeOffset? DeletedAt { get; private set; }", generated);
        Assert.Contains("public global::System.Boolean IsDeleted => DeletedAt is not null;", generated);
        Assert.Contains("public void Delete(global::System.DateTimeOffset now)", generated);
        Assert.Contains("public void Restore()", generated);
    }


    private static CSharpCompilation CreateCompilation(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);

        PortableExecutableReference[] references =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(EntityGenerator).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(EntityAttribute<>).Assembly.Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
        ];

        return CSharpCompilation.Create("Test", [syntaxTree], references);
    }
}