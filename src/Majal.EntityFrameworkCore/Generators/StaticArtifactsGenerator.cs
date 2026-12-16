using System.Text;
using Majal.Generators;
using Majal.Generators.SoftDeletables;
using Majal.Generators.Caching;
using Majal.Generators.Events;
using Majal.Generators.Persistence;
using Majal.Generators.Queries;
using Majal.Generators.Scopes;
using Majal.Generators.Translatables;
using Majal.Generators.Json;
using Majal.Generators.Transactions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.EntityFrameworkCore.Generators;

[Generator]
public sealed class StaticArtifactsGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var dbContextDeclarations = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) =>
                {
                    if (node is not ClassDeclarationSyntax { BaseList.Types.Count: > 0 } declaration)
                        return false;

                    return declaration.BaseList!.Types.Any(baseType =>
                        baseType.Type.ToString().StartsWith("MajalDbContext", StringComparison.Ordinal));
                },
                static (_, _) => true)
            .Collect();

        context.RegisterSourceOutput(dbContextDeclarations, (ctx, declarations) =>
        {
            if (declarations.IsDefaultOrEmpty) return;

            ctx.AddSource("ScopeFilterConvention.g.cs",
                SourceText.From(new ScopeFilterConventionTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalQueryableExtensions.g.cs",
                SourceText.From(new QueryableExtensionsTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalKeysetPagination.g.cs",
                SourceText.From(new KeysetPaginationTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalDomainEventInterceptor.g.cs",
                SourceText.From(new DomainEventReactionInterceptorTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalCacheInvalidationInterceptor.g.cs",
                SourceText.From(new CacheInvalidationInterceptorTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalAfterCommitInterceptor.g.cs",
                SourceText.From(new AfterCommitInterceptorTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalJsonConversion.g.cs",
                SourceText.From(new JsonConversionTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalModelConvention.g.cs",
                SourceText.From(new ModelConventionTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalSaveChangesInterceptor.g.cs",
                SourceText.From(new SaveChangesInterceptorTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("SoftDeleteFilterConvention.g.cs",
                SourceText.From(new SoftDeleteConventionTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("TranslatableFilterConvention.g.cs",
                SourceText.From(new TranslatableConventionTemplate().TransformText(), Encoding.UTF8));
            ctx.AddSource("MajalDbContext.g.cs",
                SourceText.From(new MajalDbContextTemplate().TransformText(), Encoding.UTF8));
        });
    }
}