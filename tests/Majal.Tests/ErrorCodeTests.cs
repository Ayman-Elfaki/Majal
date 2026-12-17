using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.Generators.Errors;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class ErrorCodeTests
{
    private const string Rules =
        """
        using Majal;

        namespace App;

        public sealed class SlotTakenException(string message) : DomainException(message, "slot_taken");

        public sealed class CustomRule(string message, string? code = null) : DomainException(message, code);

        [StateMachine]
        public enum BookingStatus { Held, Paid }

        public static class Rules
        {
            private const string Duplicate = "duplicate_order_items";

            public static void Check(bool bad, string name)
            {
                Guard.Against(bad, "The order contains duplicates.", Duplicate);
                Guard.Against(bad, code: "unknown_order_items", message: "The order contains unknown items.");
                Guard.NotBlank(name, "Name", "name_required");
                Guard.NotBlank(name, "Name");                       // no code: the built-in "required"
                Guard.Against(bad, "Not a constant code.", name);   // not a constant: not listed
                throw new ConflictException("Taken.", "slug_taken");
            }

            public static void More(bool bad) => throw new CustomRule("Custom.", "custom_rule");
        }
        """;

    [Fact]
    public void Catalog_ListsTheProjectsCodes_TheTransitionCodes_AndMajalsOwn()
    {
        var result = GeneratorHarness.Run(Rules, new ErrorCodeCatalogGenerator());

        Assert.Empty(result.CompilationErrors);
        var catalog = result.Generated("MajalErrorCodes.g.cs");
        Assert.Contains("internal static class ProbeErrorCodes", catalog);
        Assert.Contains("public const string DuplicateOrderItems = \"duplicate_order_items\";", catalog);
        Assert.Contains("public const string UnknownOrderItems = \"unknown_order_items\";", catalog);
        Assert.Contains("public const string NameRequired = \"name_required\";", catalog);
        Assert.Contains("public const string SlugTaken = \"slug_taken\";", catalog);
        Assert.Contains("public const string CustomRule = \"custom_rule\";", catalog);
        Assert.Contains("public const string InvalidBookingStatusTransition = \"invalid_booking_status_transition\";", catalog);
        Assert.Contains("public const string Required = \"required\";", catalog);
        Assert.Contains("public const string OutOfScope = \"out_of_scope\";", catalog);
        Assert.DoesNotContain("\"Name\"", catalog);
        // slot_taken is passed inside the exception's own declaration, which is a constructor call too.
        Assert.Contains("\"slot_taken\"", catalog);
    }

    [Fact]
    public void Catalog_IsNotEmitted_WithoutMajal()
    {
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("NoMajal",
            [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText("class C { }", cancellationToken: TestContext.Current.CancellationToken)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
        var driver = GeneratorHarness.CreateDriver(new ErrorCodeCatalogGenerator()).RunGenerators(compilation, TestContext.Current.CancellationToken);

        Assert.Empty(driver.GetRunResult().GeneratedTrees);
    }

    [Fact]
    public async Task Analyzer_Reports_ACodeThatIsNotSnakeCase()
    {
        var diagnostics = await Analyze(
            """
            using Majal;
            public static class Rules
            {
                public static void Check(bool bad)
                {
                    Guard.Against(bad, "One.", "OrderEmpty");
                    Guard.Against(bad, "Two.", "order-empty");
                    Guard.Against(bad, "Three.", "order_empty_2");
                    throw new DomainException("Four.", "Bad Code");
                }
            }
            """);

        var codes = diagnostics.Where(d => d.Id == ErrorCodeAnalyzer.NotSnakeCaseId)
            .Select(d => d.GetMessage()).ToList();
        Assert.Equal(3, codes.Count);
        Assert.Contains(codes, m => m.Contains("'OrderEmpty'"));
        Assert.Contains(codes, m => m.Contains("'order-empty'"));
        Assert.Contains(codes, m => m.Contains("'Bad Code'"));
    }

    [Fact]
    public async Task Analyzer_Reports_OneCodeWithTwoMessages()
    {
        var diagnostics = await Analyze(
            """
            using Majal;
            public static class Rules
            {
                public static void Check(bool bad, string name)
                {
                    Guard.Against(bad, "The slot is taken.", "slot_taken");
                    Guard.Against(bad, "That slot is gone.", "slot_taken");
                    Guard.Against(bad, "The slot is taken.", "slot_taken");
                    Guard.Against(bad, $"{name} is taken.", "name_taken");   // not a constant message
                    Guard.Against(bad, "A name is taken.", "name_taken");
                }
            }
            """);

        var several = diagnostics.Where(d => d.Id == ErrorCodeAnalyzer.SeveralMessagesId).ToList();
        Assert.Equal(3, several.Count);
        Assert.All(several, d => Assert.Contains("'slot_taken' is used with 2 different messages", d.GetMessage()));
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source)
    {
        var compilation = GeneratorHarness.Compile(source);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return await compilation.WithAnalyzers([new ErrorCodeAnalyzer()]).GetAnalyzerDiagnosticsAsync();
    }
}
