using System.Collections.Immutable;
using Majal.Generators.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Majal.Generators;

/// <summary>Checks how aggregates, decisions, ids and rows are used.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UsageAnalyzer : DiagnosticAnalyzer
{
    private static readonly HashSet<string> Writes =
    [
        "ExecuteUpdate", "ExecuteUpdateAsync", "ExecuteDelete", "ExecuteDeleteAsync", "Add", "AddAsync", "AddRange", "AddRangeAsync",
        "Update", "UpdateRange", "Remove", "RemoveRange", "Attach", "AttachRange",
    ];

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
    [
        MajalDiagnostics.AcceptedByHand, MajalDiagnostics.IdentityChanged, MajalDiagnostics.DecisionDropped, MajalDiagnostics.StateForgotten,
        MajalDiagnostics.RowWritten, MajalDiagnostics.EmptyId,
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterOperationAction(CheckCreation, OperationKind.ObjectCreation);
        context.RegisterOperationAction(CheckDefault, OperationKind.DefaultValue);
        context.RegisterOperationAction(CheckWith, OperationKind.With);
        context.RegisterOperationAction(CheckStatement, OperationKind.ExpressionStatement);
        context.RegisterOperationAction(CheckReturn, OperationKind.Return);
        context.RegisterOperationAction(CheckSwitchExpression, OperationKind.SwitchExpression);
        context.RegisterOperationAction(CheckSwitch, OperationKind.Switch);
        context.RegisterOperationAction(CheckInvocation, OperationKind.Invocation);
    }

    private static void Report(OperationAnalysisContext context, DiagnosticDescriptor descriptor, params string[] arguments) =>
        context.ReportDiagnostic(Diagnostic.Create(descriptor, context.Operation.Syntax.GetLocation(), arguments));

    private static void CheckCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        if (creation.Arguments.Length == 0 && IsId(creation.Type)) Report(context, MajalDiagnostics.EmptyId, creation.Type!.Name);
        if (AcceptedState(creation.Type) is { } state) Report(context, MajalDiagnostics.AcceptedByHand, state.Name);
    }

    private static void CheckDefault(OperationAnalysisContext context)
    {
        if (IsId(context.Operation.Type)) Report(context, MajalDiagnostics.EmptyId, context.Operation.Type!.Name);
    }

    private static bool IsId(ITypeSymbol? type) => type?.HasMajalAttribute("IdAttribute") ?? false;

    private static ITypeSymbol? AcceptedState(ITypeSymbol? type) =>
        Signatures.IsMajal(type, "Accepted") && type is INamedTypeSymbol { TypeArguments: { Length: 1 } arguments } && FeatureModel.AggregateOf(arguments[0]) is not null ? arguments[0] : null;

    private static void CheckWith(OperationAnalysisContext context)
    {
        var with = (IWithOperation)context.Operation;
        var changed = with.Initializer.Initializers.OfType<ISimpleAssignmentOperation>()
            .Select(a => (a.Target as IMemberReferenceOperation)?.Member.Name).ToList();
        if (AcceptedState(with.Type) is { } state && changed.Contains("State")) Report(context, MajalDiagnostics.AcceptedByHand, state.Name);
        if (FeatureModel.AggregateOf(with.Type) is null) return;
        var isWorkflow = FeatureModel.AggregateOf(with.Type)!.HasMajalAttribute("WorkflowAttribute");
        foreach (var name in changed.Where(n => n is "Id" or "Version" || (isWorkflow && n == "Deadline"))) Report(context, MajalDiagnostics.IdentityChanged, name!, with.Type!.Name);
    }

    private static void CheckStatement(OperationAnalysisContext context)
    {
        var value = ((IExpressionStatementOperation)context.Operation).Operation;
        if (value is not IAssignmentOperation && (Signatures.IsMajal(value.Type, "Decision") || MayBeRefusal(value) || PromisesAnswer(value.Type))) Report(context, MajalDiagnostics.DecisionDropped);
    }

    /// <summary>
    /// A method that says <c>Task</c> can return a <c>Task&lt;Refused?&gt;</c>, and its caller never hears of the refusal. A lambda
    /// is left alone, as a test hands one over to see it throw.
    /// </summary>
    private static void CheckReturn(OperationAnalysisContext context)
    {
        if (((IReturnOperation)context.Operation).ReturnedValue is not IConversionOperation { Type: INamedTypeSymbol { IsGenericType: false } } returned) return;
        for (var outer = returned.Parent; outer is not null; outer = outer.Parent)
        {
            if (outer is IAnonymousFunctionOperation) return;
        }

        if (PromisesAnswer(returned.Operand.Type))
            context.ReportDiagnostic(Diagnostic.Create(MajalDiagnostics.DecisionDropped, returned.Syntax.GetLocation()));
    }

    /// <summary>Whether it is a task of a decision or of a <c>Refused?</c>.</summary>
    private static bool PromisesAnswer(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments: { Length: 1 } results }
        && (Signatures.IsMajal(results[0], "Decision") || (Signatures.IsMajal(results[0], "Refused") && results[0].NullableAnnotation == NullableAnnotation.Annotated));

    /// <summary>Whether it is a call that returns <c>Refused?</c>, awaited or not. What is a refusal for sure was asked for.</summary>
    private static bool MayBeRefusal(IOperation value)
    {
        if (!Signatures.IsMajal(value.Type, "Refused")) return false;
        var call = value is IAwaitOperation awaited ? awaited.Operation : value;
        // ConfigureAwait has its result from the task.
        if (call is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } task }) call = task;
        var returned = (call as IInvocationOperation)?.TargetMethod.ReturnType;
        if (value is IAwaitOperation) returned = returned is INamedTypeSymbol { TypeArguments.Length: 1 } promise ? promise.TypeArguments[0] : null;
        return returned?.NullableAnnotation == NullableAnnotation.Annotated;
    }

    private static void CheckSwitchExpression(OperationAnalysisContext context)
    {
        var choice = (ISwitchExpressionOperation)context.Operation;
        // Roslyn 5.9 does not count closed types here: true can be trusted, false cannot.
        if (choice.IsExhaustive || CasesOf(choice.Value.Type) is not { } cases) return;
        ReportMissing(context, choice.Value.Type!, cases, choice.Arms.Where(a => a.Guard is null).Select(a => a.Pattern));
    }

    /// <summary>C# itself never checks a switch statement, so a forgotten state would silently do nothing.</summary>
    private static void CheckSwitch(OperationAnalysisContext context)
    {
        var choice = (ISwitchOperation)context.Operation;
        var clauses = choice.Cases.SelectMany(c => c.Clauses).ToList();
        if (CasesOf(choice.Value.Type) is not { } cases || clauses.Any(c => c.CaseKind == CaseKind.Default)) return;
        var patterns = clauses.OfType<IPatternCaseClauseOperation>().Where(c => c.Guard is null).Select(c => c.Pattern).ToList();
        ReportMissing(context, choice.Value.Type!, cases, patterns);
    }

    private static void ReportMissing(OperationAnalysisContext context, ITypeSymbol type, IEnumerable<ITypeSymbol> cases, IEnumerable<IPatternOperation> patterns)
    {
        var missing = cases.Where(c => !patterns.Any(p => Covers(p, c))).Select(c => $"'{c.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}'").ToList();
        if (missing.Count == 0) return;
        context.ReportDiagnostic(Diagnostic.Create(MajalDiagnostics.StateForgotten, context.Operation.Syntax.GetFirstToken().GetLocation(),
            type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), string.Join(", ", missing)));
    }

    /// <summary>What a switch over the type has to handle: the states of an aggregate, or both sides of a decision.</summary>
    private static List<ITypeSymbol>? CasesOf(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named) return null;
        if (Signatures.IsMajal(named, "Decision") || Signatures.IsMajal(named, "Answer") || Signatures.IsMajal(named, "SliceResult"))
        {
            return [.. named.InstanceConstructors.Where(c => c.Parameters.Length == 1).Select(c => c.Parameters[0].Type)];
        }

        if (!AggregateModel.IsAggregate(named)) return null;
        List<ITypeSymbol> states = [.. named.GetTypeMembers().Where(t => t.HasMajalAttribute("StateAttribute"))];
        return states.Count == 0 ? null : states;
    }

    private static bool Covers(IPatternOperation pattern, ITypeSymbol state) => pattern switch
    {
        IDiscardPatternOperation => true,
        IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or } or => Covers(or.LeftPattern, state) || Covers(or.RightPattern, state),
        INegatedPatternOperation { Pattern: ITypePatternOperation or IDeclarationPatternOperation } not => !Covers(not.Pattern, state),
        IDeclarationPatternOperation declaration => declaration.MatchedType is null || Is(state, declaration.MatchedType),
        ITypePatternOperation type => Is(state, type.MatchedType),
        IRecursivePatternOperation { PropertySubpatterns.Length: 0, DeconstructionSubpatterns.Length: 0 } recursive => Is(state, recursive.MatchedType),
        _ => false,
    };

    private static bool Is(ITypeSymbol state, ITypeSymbol type) =>
        SymbolEqualityComparer.Default.Equals(state, type) || SymbolEqualityComparer.Default.Equals(state.BaseType, type);

    private static void CheckInvocation(OperationAnalysisContext context)
    {
        var call = (IInvocationOperation)context.Operation;
        var method = call.TargetMethod;
        if (!Writes.Contains(method.Name) || method.ContainingType.ContainingNamespace?.ToDisplayString() != "Microsoft.EntityFrameworkCore") return;
        var row = method.TypeArguments.Concat(method.ContainingType.TypeArguments)
            .Concat(call.Arguments.Select(a => a.Value is IConversionOperation conversion ? conversion.Operand.Type : a.Value.Type))
            .FirstOrDefault(t => t is not null && (t.Implements("IRow") || t.Implements("IEntityRow")));
        if (row is not null) Report(context, MajalDiagnostics.RowWritten, method.Name, row.Name);
    }
}
