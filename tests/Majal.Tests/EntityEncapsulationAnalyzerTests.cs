using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.Common.CodeFixes;
using Majal.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public sealed class EntityEncapsulationAnalyzerTests
{
    private const string Source =
        """
        using Majal;

        public interface INamed { string Name { get; set; } }

        [Entity]
        public partial class Room : INamed
        {
            public Room() { }                                    // MJ018
            private Room(int capacity) { Capacity = capacity; }  // fine

            public string Name { get; set; } = "";               // fine: INamed needs the setter
            public int Capacity { get; set; }                    // MJ017
            public string Code { get; init; } = "";              // MJ017
            public string Slug { get; private set; } = "";       // fine
            public string Notes { get; protected set; } = "";    // fine
            internal string Draft { get; set; } = "";            // fine: not public
            public static int Count { get; set; }                // fine: not state of a room
        }

        [Entity, Aggregate]
        public sealed partial class Booking(string reference)    // MJ018 (primary constructor)
        {
            public string Reference { get; } = reference;
        }

        [Entity]
        public abstract partial class Space
        {
            public Space() { }                                   // fine: abstract
        }

        public sealed partial class Suite : Space               // an entity through its base type
        {
            public Suite() { }                                   // MJ018
            public int Beds { get; set; }                        // MJ017
        }

        public class Plain
        {
            public Plain() { }
            public int Value { get; set; }                       // fine: not an entity
        }
        """;

    [Fact]
    public async Task Reports_PublicSetters_OfEntities()
    {
        var setters = (await Analyze(Source))
            .Where(d => d.Id == EntityEncapsulationAnalyzer.PublicSetterId)
            .Select(d => d.GetMessage())
            .OrderBy(m => m, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(3, setters.Count);
        Assert.Contains("'Room.Capacity' has a public set accessor", setters[0]);
        Assert.Contains("'Room.Code' has a public init accessor", setters[1]);
        Assert.Contains("'Suite.Beds' has a public set accessor", setters[2]);
    }

    [Fact]
    public async Task Reports_PublicConstructors_OfConcreteEntities()
    {
        var constructors = (await Analyze(Source))
            .Where(d => d.Id == EntityEncapsulationAnalyzer.PublicConstructorId)
            .Select(d => d.GetMessage())
            .OrderBy(m => m, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["'Booking' has a public constructor; create it through a static factory that validates its input",
            "'Room' has a public constructor; create it through a static factory that validates its input",
            "'Suite' has a public constructor; create it through a static factory that validates its input"], constructors);
    }

    [Fact]
    public async Task Diagnostics_AreSuggestions_ByDefault()
    {
        var diagnostics = await Analyze(Source);

        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Info, d.Severity));
    }

    [Theory]
    [InlineData("public int Capacity { get; set; }", "public int Capacity { get; private set; }")]
    [InlineData("public string Code { get; init; } = \"\";", "public string Code { get; private init; } = \"\";")]
    public async Task CodeFix_MakesTheAccessorPrivate(string before, string after)
    {
        var source = $"using Majal; [Entity] public partial class Room {{ {before} }}";

        var fixedSource = await ApplyFix(source);

        Assert.Equal($"using Majal; [Entity] public partial class Room {{ {after} }}", fixedSource);
    }

    [Fact]
    public async Task CodeFix_IsNotOffered_ForARequiredMember()
    {
        const string source = "using Majal; [Entity] public partial class Room { public required int Capacity { get; set; } }";

        Assert.Equal(source, await ApplyFix(source));
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source) =>
        await GeneratorHarness.Compile(source).WithAnalyzers([new EntityEncapsulationAnalyzer()]).GetAnalyzerDiagnosticsAsync();

    private static async Task<string> ApplyFix(string source)
    {
        var diagnostic = (await Analyze(source)).Single(d => d.Id == EntityEncapsulationAnalyzer.PublicSetterId);

        var workspace = new AdhocWorkspace();
        var document = workspace.AddProject("Test", LanguageNames.CSharp)
            .AddMetadataReferences(GeneratorHarness.Compile().References)
            .AddDocument("Source0.cs", source);

        var actions = new List<CodeAction>();
        await new EntityEncapsulationCodeFix().RegisterCodeFixesAsync(
            new CodeFixContext(document, diagnostic, (a, _) => actions.Add(a), CancellationToken.None));
        if (actions.Count == 0) return source;

        var operation = (await actions[0].GetOperationsAsync(CancellationToken.None)).OfType<ApplyChangesOperation>().Single();
        return (await operation.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();
    }
}
