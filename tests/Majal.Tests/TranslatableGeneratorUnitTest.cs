using System.Globalization;
using Majal.Generators.Entities;
using Majal.Generators.Translatables;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

public class TranslatableGeneratorUnitTest
{
    private const string MajalNamespace = TranslatableGenerator.AttributeNamespace;

    [Fact]
    public void GeneratesTranslatableEntity()
    {
        const string source =
            $"""
             using {MajalNamespace};
                
             [Entity]
             [Translatable]
             partial class TranslatableEntity;
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new EntityGenerator(),new TranslatableGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Translatable.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        string[] markers =
        [
            $"global::{MajalNamespace}.ITranslatable"
        ];

        var classDefinition = $"partial class TranslatableEntity : {string.Join(", ", markers)}";

        Assert.NotNull(generated);
        Assert.Contains(classDefinition, generated);
        Assert.Contains("public required string Locale { get; set; }", generated);
    }

    [Fact]
    public void GeneratesTranslatableExtensions_WithConstructorLocales()
    {
        const string source =
            $"""
             using {MajalNamespace};

             [assembly: TranslatableOptions("ar", "en")]
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new TranslatableGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("TranslatableExtensions.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("namespace Majal;", generated);
        Assert.Contains("public static readonly string[] Locales = [\"ar\", \"en\"];", generated);
        Assert.Contains("public static void ThrowIfMissingTranslations(", generated);
        Assert.Contains("public static bool IsMissingTranslations(", generated);
        Assert.Contains("public static bool IsLocaleSupported(", generated);
    }

    [Fact]
    public void GeneratesTranslatableExtensions_WithNamedPropertiesAndCustomNamespace()
    {
        const string source =
            $"""
             using {MajalNamespace};

             [assembly: TranslatableOptions("ar", "en", "fr", Namespace = "Custom.Localization")]
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new TranslatableGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("TranslatableExtensions.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("namespace Custom.Localization;", generated);
        Assert.Contains("public static readonly string[] Locales = [\"ar\", \"en\", \"fr\"];", generated);
    }

    [Fact]
    public void DoesNotGenerateTranslatableExtensions_WhenNoLocalesProvided()
    {
        const string source =
            $"""
             using {MajalNamespace};

             [assembly: TranslatableOptions]

             [Entity]
             [Translatable]
             partial class TranslatableEntity;
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new EntityGenerator(), new TranslatableGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var extensions = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("TranslatableExtensions.g.cs", StringComparison.OrdinalIgnoreCase));

        Assert.Null(extensions);
    }

    [Fact]
    public void GeneratesLocalizedTypes_WithAPropertyPerLocale_AndCompiles()
    {
        const string source =
            $$"""
             using {{MajalNamespace}};

             [assembly: TranslatableOptions("en", "pt-BR", "ar")]

             public static class Usage
             {
                 public static string Read(LocalizedText text, OptionalLocalizedText optional, Localized<int?> logo) =>
                     text.En + text.PtBr + text.Ar + text.In("pt") + optional.In("ar") + logo.PtBr + logo.In("ar");
             }
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new TranslatableGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics,
            TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        var errors = outputCompilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(errors);
    }

    [Fact]
    public void LocalizedText_ThrowsTheConfiguredException_ForABlankText()
    {
        const string source =
            $$"""
             using {{MajalNamespace}};

             [assembly: TranslatableOptions("en", "ar", RequiredTextException = typeof(App.AppError))]

             namespace App
             {
                 public sealed class AppError(string message, string code) : System.Exception(message)
                 {
                     public string Code { get; } = code;
                 }
             }
             """;

        var driver = CSharpGeneratorDriver.Create(new TranslatableGenerator());
        driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out var output, out var diagnostics,
            TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);

        var generated = output.SyntaxTrees.Single(t => t.FilePath.EndsWith("LocalizedText.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("throw new global::App.AppError($\"The text in '{locale}' is required.\", \"required\");", generated);
        Assert.DoesNotContain("global::Majal.DomainException", generated);

        using var image = new System.IO.MemoryStream();
        var emitted = output.Emit(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));

        var assembly = System.Reflection.Assembly.Load(image.ToArray());
        var localizedText = assembly.GetTypes().Single(t => t.Name == "LocalizedText");
        var thrown = Assert.Throws<System.Reflection.TargetInvocationException>(() =>
            System.Activator.CreateInstance(localizedText, "Hello", " "));
        Assert.Equal("App.AppError", thrown.InnerException!.GetType().FullName);
        Assert.Equal("required", thrown.InnerException.GetType().GetProperty("Code")!.GetValue(thrown.InnerException));
    }

    [Fact]
    public void DoesNotGenerateLocalizedText_WhenTurnedOff()
    {
        const string source =
            $"""
             using {MajalNamespace};

             [assembly: TranslatableOptions("en", "ar", GenerateLocalizedText = false)]
             """;

        var driver = CSharpGeneratorDriver.Create(new TranslatableGenerator());
        var result = driver.RunGenerators(CreateCompilation(source), TestContext.Current.CancellationToken);

        Assert.DoesNotContain(result.GetRunResult().GeneratedTrees,
            t => t.FilePath.EndsWith("LocalizedText.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void GeneratedTranslatableExtensions_CompilesWithoutDiagnostics()
    {
        const string source =
            $"""
             using System.Collections.Generic;
             using {MajalNamespace};

             [assembly: TranslatableOptions("ar", "en")]

             [Entity]
             [Translatable]
             partial class TranslatableEntity;
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new EntityGenerator(), new TranslatableGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics, TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        var errors = outputCompilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error);
        Assert.Empty(errors);
    }

    [Fact]
    public void GeneratesTranslatableEntity_WithDefaultLocaleType_NamedArgument()
    {
        const string source =
            $"""
             using {MajalNamespace};

             [assembly: TranslatableOptions(DefaultLocaleType = typeof(int))]

             [Entity]
             [Translatable]
             partial class TranslatableEntity;
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new EntityGenerator(), new TranslatableGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Translatable.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("partial class TranslatableEntity : global::Majal.ITranslatable<int>", generated);
        Assert.Contains("public required int Locale { get; set; }", generated);
    }

    [Fact]
    public void GeneratesTranslatableEntity_WithDefaultLocaleType_WithLocales()
    {
        const string source =
            $"""
             using {MajalNamespace};

             [assembly: TranslatableOptions("ar", "en", DefaultLocaleType = typeof(int))]

             [Entity]
             [Translatable]
             partial class TranslatableEntity;
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new EntityGenerator(), new TranslatableGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var entityGenerated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Translatable.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        var extGenerated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("TranslatableExtensions.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(entityGenerated);
        Assert.Contains("partial class TranslatableEntity : global::Majal.ITranslatable<int>", entityGenerated);
        Assert.Contains("public required int Locale { get; set; }", entityGenerated);

        Assert.NotNull(extGenerated);
        Assert.Contains("public static readonly string[] Locales = [\"ar\", \"en\"];", extGenerated);
        Assert.Contains("public static void ThrowIfMissingTranslations(this global::System.Collections.Generic.IEnumerable<global::Majal.ITranslatable<int>> translations)", extGenerated);
    }

    [Fact]
    public void GeneratedTranslatableExtensions_UsesCaseInsensitiveCheck_AndDomainException()
    {
        const string source =
            $"""
             using {MajalNamespace};

             [assembly: TranslatableOptions("ar", "en")]
             """;

        var compilation = CreateCompilation(source);

        var driver = CSharpGeneratorDriver.Create(new TranslatableGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("TranslatableExtensions.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("StringComparer.OrdinalIgnoreCase", generated);
        Assert.Contains("throw new global::Majal.DomainException(", generated);
        Assert.Contains("\"missing_translations\"", generated);
        Assert.Contains("throw new global::System.ArgumentNullException(", generated);
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);

        PortableExecutableReference[] references =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(TranslatableGenerator).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(CultureInfo).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(TranslatableAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
        ];

        return CSharpCompilation.Create("Test", [syntaxTree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
}