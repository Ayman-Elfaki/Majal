using Majal.Generators.Entities;
using Majal.Generators.Sortables;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

public class SortableGeneratorUnitTest
{
    private const string EntitiesNamespace = SortableGenerator.AttributeNamespace;

    [Fact]
    public void GeneratesSortableEntity()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             [Sortable]
             public partial class SortableEntity;
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new SortableGenerator(), new EntityGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Sortable.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        string[] markers =
        [
            $"global::{EntitiesNamespace}.ISortable"
        ];

        var classDefinition = $"public partial class SortableEntity : {string.Join(", ", markers)}";

        Assert.NotNull(generated);
        Assert.Contains(classDefinition, generated);
        Assert.Contains("public global::System.Int32 SortOrder { get; private set; }", generated);
        Assert.Contains("public void MoveTo(global::System.Int32 sortOrder)", generated);
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);

        PortableExecutableReference[] references =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(SortableGenerator).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(SortableAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
        ];

        return CSharpCompilation.Create("Test", [syntaxTree], references);
    }
}