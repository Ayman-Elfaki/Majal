using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

/// <summary>Makes every <c>[Repository]</c> interface the repository of its aggregate, so its finders have rows to look in.</summary>
[Generator]
public sealed class RepositoryGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.Emit(context.Read("Majal.RepositoryAttribute`1", RepositoryModel.Extract), m => $"{m.Shape.HintName}.Repository", m => new RepositoryTemplate(m).TransformText());
}

internal sealed class RepositoryTemplate(RepositoryModel model) : BaseTemplate
{
    /// <summary>The class nested in the interface that implements it.</summary>
    public const string Implementation = "Generated";

    public override string TransformText()
    {
        var repository = $"global::Majal.IRepository<{model.Aggregate}, {model.IdType}, {model.RowType}>";
        const string task = "global::System.Threading.Tasks.Task";
        const string token = "global::System.Threading.CancellationToken cancellationToken";
        var where = $"global::System.Linq.Expressions.Expression<global::System.Func<{model.RowType}, bool>> where";
        using (OpenPartialType(model.Shape, [repository]))
        {
            WriteLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
            using (Block($"internal sealed class {Implementation}({repository} inner) : {model.Shape.FullyQualifiedName}"))
            {
                WriteLines($$"""
                    public {{task}}<{{model.Aggregate}}?> FindAsync({{model.IdType}} id, {{token}}) => inner.FindAsync(id, cancellationToken);

                    public {{task}}<{{model.Aggregate}}?> FindAsync({{where}}, {{token}}) => inner.FindAsync(where, cancellationToken);

                    public {{task}}<global::System.Collections.Generic.IReadOnlyList<{{model.Aggregate}}>> ListAsync({{where}}, int limit, {{token}}) => inner.ListAsync(where, limit, cancellationToken);

                    global::Majal.Decision<TState> global::Majal.IRepository<{{model.Aggregate}}, {{model.IdType}}>.Save<TState>(global::Majal.Decision<TState> decision) => inner.Save(decision);
                    """);
            }
        }

        return ToString();
    }
}
