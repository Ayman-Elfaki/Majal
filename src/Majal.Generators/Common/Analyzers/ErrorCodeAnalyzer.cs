using System.Collections.Concurrent;
using System.Collections.Immutable;
using Majal.Generators.Errors;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Majal.Common.Analyzers;

/// <summary>
/// Checks the error codes passed to <c>Guard</c> and <c>DomainException</c>: a code is snake_case (MJ015), because front
/// ends look it up as a translation key, and one code goes with one message (MJ016), because a front end shows one text
/// for it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ErrorCodeAnalyzer : DiagnosticAnalyzer
{
    public const string NotSnakeCaseId = "MJ015";
    public const string SeveralMessagesId = "MJ016";

    private static readonly DiagnosticDescriptor NotSnakeCase = new(
        id: NotSnakeCaseId,
        title: "Error codes are snake_case",
        messageFormat: "Error code '{0}' is not snake_case (lower-case words joined by '_')",
        category: "Naming",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor SeveralMessages = new(
        id: SeveralMessagesId,
        title: "One error code has one message",
        messageFormat: "Error code '{0}' is used with {1} different messages; a front end translating '{0}' shows only one of them",
        category: "Design",
        defaultSeverity: DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(NotSnakeCase, SeveralMessages);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName("Majal.Guard") is null) return;

            var uses = new ConcurrentBag<(string Code, string Message, Location Location)>();
            start.RegisterOperationAction(operation =>
            {
                if (ErrorCodeUsage.Read(operation.Operation) is not { } use) return;

                if (!ErrorCodeUsage.IsSnakeCase(use.Code))
                    operation.ReportDiagnostic(Diagnostic.Create(NotSnakeCase, use.Location, use.Code));

                if (use.Message is { } message)
                    uses.Add((use.Code, message, use.Location));
            }, OperationKind.Invocation, OperationKind.ObjectCreation);

            start.RegisterCompilationEndAction(end =>
            {
                foreach (var group in uses.GroupBy(u => u.Code, StringComparer.Ordinal))
                {
                    var messages = group.Select(u => u.Message).Distinct(StringComparer.Ordinal).Count();
                    if (messages < 2) continue;

                    foreach (var use in group.OrderBy(u => u.Location.SourceTree?.FilePath, StringComparer.Ordinal)
                                 .ThenBy(u => u.Location.SourceSpan.Start))
                        end.ReportDiagnostic(Diagnostic.Create(SeveralMessages, use.Location, group.Key, messages));
                }
            });
        });
    }
}
