using System.Collections.Immutable;
using Majal.Common.Analyzers;
using Majal.EntityFrameworkCore.Analyzers;
using Majal.Generators.Domain;
using Majal.Generators.Registration;
using Majal.Generators.StateMachines;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Tests;

public class HotelPatternGeneratorTests
{
    // Stand-ins for the EF Core and DI types the EF Core analyzers and generator look for.
    private const string Stubs =
        """
        namespace Microsoft.EntityFrameworkCore
        {
            public static class EntityFrameworkQueryableExtensions
            {
                public static System.Linq.IQueryable<T> IgnoreQueryFilters<T>(this System.Linq.IQueryable<T> source) => source;
                public static System.Linq.IQueryable<T> IgnoreQueryFilters<T>(this System.Linq.IQueryable<T> source,
                    System.Collections.Generic.IReadOnlyCollection<string> names) => source;
            }
        }

        namespace Microsoft.Extensions.DependencyInjection
        {
            public interface IServiceCollection;
        }

        namespace Majal
        {
            public interface IMajalBuilder
            {
                Microsoft.Extensions.DependencyInjection.IServiceCollection Services { get; }
            }

            public static class MajalQueryFilters
            {
                public static readonly string[] SoftDeleteOnly = ["soft-delete"];
            }
        }
        """;

    [Fact]
    public void StateMachine_GeneratesTransitionsFromTheMembers()
    {
        const string source =
            """
            using Majal;

            namespace Shop;

            [StateMachine]
            public enum PaymentStatus
            {
                [TransitionsTo(PaymentStatus.Captured, PaymentStatus.Failed)]
                Pending,
                [TransitionsTo(PaymentStatus.Refunded)]
                Captured,
                Failed,
                Refunded,
            }
            """;

        var generated = Generate(source, new StateMachineGenerator()).Single(t => t.Contains("PaymentStatusTransitions"));

        Assert.Contains("namespace Shop;", generated);
        Assert.Contains("public static partial class PaymentStatusTransitions", generated);
        Assert.Contains("public const global::System.String InvalidTransitionCode = \"invalid_payment_status_transition\";", generated);
        Assert.Contains("private static readonly global::Shop.PaymentStatus[] _fromPending = new[] { global::Shop.PaymentStatus.Captured, global::Shop.PaymentStatus.Failed };", generated);
        Assert.Contains("private static readonly global::Shop.PaymentStatus[] _fromRefunded = global::System.Array.Empty<global::Shop.PaymentStatus>();", generated);
        Assert.Contains("public static global::Shop.PaymentStatus TransitionTo(this global::Shop.PaymentStatus current, global::Shop.PaymentStatus target)", generated);
    }

    [Fact]
    public void StateMachine_ForANestedInternalEnum_IsInternalAndPrefixedWithItsContainer()
    {
        const string source =
            """
            using Majal;

            public class Order
            {
                [StateMachine]
                internal enum Stage { [TransitionsTo(Stage.Done)] Draft, Done }
            }
            """;

        var generated = Generate(source, new StateMachineGenerator()).Single(t => t.Contains("OrderStageTransitions"));

        Assert.Contains("internal static partial class OrderStageTransitions", generated);
        Assert.Contains("\"invalid_stage_transition\"", generated);
    }

    [Fact]
    public async Task StateMachineAnalyzer_ReportsForeignTargets_AndAMissingStateMachine()
    {
        const string source =
            """
            using Majal;

            public enum Other { X }

            [StateMachine]
            public enum Status { [TransitionsTo(Other.X)] A, B }

            public enum Loose { [TransitionsTo(Loose.B)] A, B }
            """;

        var diagnostics = await Analyze(source, new StateMachineTransitionAnalyzer());

        var invalid = Assert.Single(diagnostics, d => d.Id == StateMachineTransitionAnalyzer.InvalidTargetId);
        Assert.Contains("'Other.X' is not a member of 'Status'", invalid.GetMessage());
        Assert.Single(diagnostics, d => d.Id == StateMachineTransitionAnalyzer.MissingStateMachineId && d.GetMessage().Contains("'Loose'"));
    }

    [Fact]
    public void Timeline_GeneratesTheListAndLog_PrivateOnSealedTypes()
    {
        const string source =
            """
            using Majal;

            [Entity, Timeline]
            public sealed partial class Visit;

            [Entity, Timeline]
            public partial class Stay;
            """;

        var generated = Generate(source, new DomainEntityGenerator());
        var visit = generated.Single(t => t.Contains("partial class Visit :") && t.Contains("global::Majal.ITimelined"));
        var stay = generated.Single(t => t.Contains("partial class Stay :") && t.Contains("global::Majal.ITimelined"));

        Assert.Contains("public global::System.Collections.Generic.IReadOnlyList<global::Majal.TimelineEntry> Timeline { get; private set; }", visit);
        Assert.Contains("private void Log(global::System.DateTimeOffset at,", visit);
        Assert.Contains("protected void Log(global::System.DateTimeOffset at,", stay);
        Assert.Contains("private void Log(global::System.DateTimeOffset at, global::System.String @event, global::Majal.Actor actor, global::System.String? note = null)", visit);
        Assert.Contains("protected void Log(global::System.DateTimeOffset at, global::System.String @event, global::Majal.Actor actor,", stay);
        Assert.Contains("timeline.Add(global::Majal.TimelineEntry.By(at, @event, actor, note));", visit);
    }

    [Fact]
    public void Aggregate_GetsPrivateTouchAndRaise_WhenSealed()
    {
        const string source =
            """
            using Majal;

            [Entity, Aggregate]
            public sealed partial class Till;
            """;

        var generated = Generate(source, new DomainEntityGenerator()).Single(t => t.Contains("IAggregate<"));

        Assert.Contains("private void Touch()", generated);
        Assert.Contains("private void Raise(global::Majal.IDomainEvent domainEvent)", generated);
    }

    [Fact]
    public void ReactionRegistration_RegistersEachReactionPerEvent_NamedAfterTheAssembly()
    {
        const string source =
            """
            using System.Threading;
            using System.Threading.Tasks;
            using Majal;

            namespace Shop;

            public sealed record Paid : IDomainEvent;
            public sealed record Shipped : IDomainEvent;

            public sealed class Notify : IDomainEventReaction<Paid>, IDomainEventReaction<Shipped>
            {
                public Task ReactAsync(Paid e, CancellationToken ct) => Task.CompletedTask;
                public Task ReactAsync(Shipped e, CancellationToken ct) => Task.CompletedTask;
            }

            public abstract class Skipped : IDomainEventReaction<Paid>
            {
                public abstract Task ReactAsync(Paid e, CancellationToken ct);
            }

            public sealed class ShopContext;

            public sealed class Bill : IDomainEventReaction<Paid, ShopContext>
            {
                public Task ReactAsync(Paid e, ShopContext db, CancellationToken ct) => Task.CompletedTask;
            }

            public class Outer
            {
                private sealed class Hidden : IDomainEventReaction<Paid>
                {
                    public Task ReactAsync(Paid e, CancellationToken ct) => Task.CompletedTask;
                }
            }
            """;

        var generated = Generate([source, Stubs], "Hotel.Sales", new MajalAssemblyRegistrationGenerator())
            .Single(t => t.Contains("MajalBuilderExtensions"));

        Assert.Contains("public static class HotelSalesMajalBuilderExtensions", generated);
        Assert.Contains("AddHotelSales(this global::Majal.IMajalBuilder builder)", generated);
        Assert.Contains("AddModelContributor<ValueObjectModelContributor>(builder)", generated);
        Assert.Contains("Scoped<global::Majal.IDomainEventReaction<global::Shop.Paid>, global::Shop.Notify>()", generated);
        Assert.Contains("Scoped<global::Majal.IDomainEventReaction<global::Shop.Shipped>, global::Shop.Notify>()", generated);
        Assert.Contains("Scoped<global::Majal.IDomainEventReaction<global::Shop.Paid, global::Shop.ShopContext>, global::Shop.Bill>()", generated);
        Assert.DoesNotContain("Skipped", generated);
        Assert.DoesNotContain("Hidden", generated);
    }

    [Fact]
    public void ReactionRegistration_IsSkipped_WithoutDependencyInjection()
    {
        const string source =
            """
            using System.Threading;
            using System.Threading.Tasks;
            using Majal;

            public sealed record Paid : IDomainEvent;
            public sealed class Notify : IDomainEventReaction<Paid>
            {
                public Task ReactAsync(Paid e, CancellationToken ct) => Task.CompletedTask;
            }
            """;

        Assert.Empty(Generate([source], "Shop", new MajalAssemblyRegistrationGenerator()));
    }

    [Fact]
    public async Task UnnamedIgnoreQueryFilters_IsReported_NamedIsNot()
    {
        const string source =
            """
            using System.Linq;
            using Microsoft.EntityFrameworkCore;

            public static class Queries
            {
                public static IQueryable<int> All(IQueryable<int> q) => q.IgnoreQueryFilters();
                public static IQueryable<int> Deleted(IQueryable<int> q) => q.IgnoreQueryFilters(Majal.MajalQueryFilters.SoftDeleteOnly);
            }
            """;

        var diagnostics = await Analyze([source, Stubs], new UnnamedIgnoreQueryFiltersAnalyzer());

        var reported = Assert.Single(diagnostics);
        Assert.Equal(UnnamedIgnoreQueryFiltersAnalyzer.DiagnosticId, reported.Id);
        Assert.Contains("q.IgnoreQueryFilters()", reported.Location.SourceTree!.ToString().Substring(reported.Location.SourceSpan.Start, reported.Location.SourceSpan.Length));
    }

    [Fact]
    public async Task UnhandledDomainEvent_IsReported_ByExactType()
    {
        const string source =
            """
            using System.Threading;
            using System.Threading.Tasks;
            using Majal;

            public abstract record OrderEvent;
            public sealed record OrderPlaced : OrderEvent;
            public sealed record OrderCanceled : OrderEvent;
            public sealed record Pinged : IDomainEvent;

            [Entity, Aggregate<OrderEvent>]
            public sealed partial class Order;

            public sealed class Reserve : IDomainEventReaction<OrderPlaced>
            {
                public Task ReactAsync(OrderPlaced e, CancellationToken ct) => Task.CompletedTask;
            }

            public sealed class Audit : IDomainEventReaction<OrderEvent>
            {
                public Task ReactAsync(OrderEvent e, CancellationToken ct) => Task.CompletedTask;
            }

            public sealed class Refund : IDomainEventReaction<OrderCanceled, object>
            {
                public Task ReactAsync(OrderCanceled e, object db, CancellationToken ct) => Task.CompletedTask;
            }
            """;

        var compilation = Compile([source], "Shop", new DomainEntityGenerator());
        var diagnostics = await compilation.WithAnalyzers([new UnhandledDomainEventAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["No IDomainEventReaction<Pinged>"],
            diagnostics.Select(d => d.GetMessage().Split(" is declared")[0]).Order().ToArray());
    }

    private static IReadOnlyList<string> Generate(string source, params IIncrementalGenerator[] generators) =>
        Generate([source], "Test", generators);

    private static IReadOnlyList<string> Generate(string[] sources, string assembly, params IIncrementalGenerator[] generators)
    {
        var driver = CSharpGeneratorDriver.Create(generators);
        var result = driver.RunGenerators(CreateCompilation(sources, assembly), TestContext.Current.CancellationToken).GetRunResult();
        return result.GeneratedTrees.Select(t => t.ToString()).ToList();
    }

    private static Compilation Compile(string[] sources, string assembly, params IIncrementalGenerator[] generators)
    {
        var driver = CSharpGeneratorDriver.Create(generators.Select(g => g.AsSourceGenerator()), parseOptions: ParseOptions);
        driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(sources, assembly), out var output, out _,
            TestContext.Current.CancellationToken);
        return output;
    }

    private static Task<ImmutableArray<Diagnostic>> Analyze(string source, DiagnosticAnalyzer analyzer) =>
        Analyze([source], analyzer);

    private static Task<ImmutableArray<Diagnostic>> Analyze(string[] sources, DiagnosticAnalyzer analyzer) =>
        CreateCompilation(sources, "Test").WithAnalyzers([analyzer])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);

    private static CSharpCompilation CreateCompilation(string[] sources, string assembly)
    {
        var trustedAssemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = trustedAssemblies
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "netstandard.dll" or "System.Private.CoreLib.dll"
                or "System.Linq.dll" or "System.Linq.Expressions.dll" or "System.Collections.dll" or "System.Threading.Tasks.dll")
            .Select(p => MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(EntityAttribute).Assembly.Location));

        return CSharpCompilation.Create(assembly,
            sources.Select(s => CSharpSyntaxTree.ParseText(s, ParseOptions)),
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
}
