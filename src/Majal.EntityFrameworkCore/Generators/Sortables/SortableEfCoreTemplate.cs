using Majal.Common.Abstractions;

namespace Majal.Generators.Sortables;

public sealed class SortableEfCoreTemplate(SortableOptions options) : BaseTemplate
{
    public override string TransformText()
    {
        Clear();
        WriteFileHeader();
        WriteLines($$"""
            namespace Majal;

            /// <summary>Provides EF Core extension methods for persisting <see cref="ISortable"/> orderings.</summary>
            public static class SortableEfCoreExtensions
            {
                /// <summary>The idsInOrder count above which ReorderAsync splits its work into batches.</summary>
                private const int ReorderBatchThreshold = {{options.BatchThreshold}};

                /// <summary>The number of ids updated per batch once ReorderBatchThreshold is exceeded.</summary>
                private const int ReorderBatchSize = {{options.BatchSize}};

                /// <summary>
                /// Persists a sort order ordering for entities matching the supplied ids, using one or more
                /// set-based EF Core bulk updates issued via <c>ExecuteUpdateAsync</c>. No entities are loaded
                /// into memory or attached to the change tracker.
                /// </summary>
                /// <remarks>
                /// When <paramref name="idsInOrder"/> has more entries than the configured batch threshold,
                /// the update is split into fixed-size batches, each issued as its own <c>UPDATE</c> statement,
                /// to keep the generated SQL CASE expression and IN list bounded. Regardless of batching, the
                /// sort order persisted for each entity is always its absolute (zero-based) position within
                /// <paramref name="idsInOrder"/>. Rows of <paramref name="source"/> that the list leaves out keep their
                /// relative order after the listed ones, so positions stay unique. Pass a filtered query (one list's items)
                /// to reorder part of a table. The statements bypass interceptors, so cached data is not invalidated.
                /// </remarks>
                /// <exception cref="global::System.ArgumentNullException">
                /// <paramref name="source"/> or <paramref name="idsInOrder"/> is <see langword="null"/>.
                /// </exception>
                /// <exception cref="global::System.ArgumentException">
                /// <paramref name="idsInOrder"/> contains a <see langword="null"/> id (when <typeparamref name="TId"/>
                /// is a reference type) or contains duplicate ids.
                /// </exception>
                public static async global::System.Threading.Tasks.Task ReorderAsync<TEntity, TId>(
                    this global::System.Linq.IQueryable<TEntity> source,
                    global::System.Collections.Generic.IReadOnlyList<TId> idsInOrder,
                    global::System.Threading.CancellationToken cancellationToken = default)
                    where TEntity : class, global::Majal.ISortable, global::Majal.IEntity<TId>
                {
                    if (source is null) throw new global::System.ArgumentNullException(nameof(source));
                    if (idsInOrder is null) throw new global::System.ArgumentNullException(nameof(idsInOrder));
                    if (idsInOrder.Count == 0) return;

                    // Single pass: reject null ids (only reachable when TId is a reference type) and duplicates.
                    var seenIds = new global::System.Collections.Generic.HashSet<TId>();
                    for (var i = 0; i < idsInOrder.Count; i++)
                    {
                        var id = idsInOrder[i];
                        if (id is null) throw new global::System.ArgumentException("idsInOrder must not contain null ids.", nameof(idsInOrder));
                        if (!seenIds.Add(id)) throw new global::System.ArgumentException("idsInOrder must not contain duplicate ids.", nameof(idsInOrder));
                    }

                    var db = (source as global::Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<global::System.IServiceProvider>)
                        ?.Instance.GetService(typeof(global::Microsoft.EntityFrameworkCore.Infrastructure.ICurrentDbContext))
                        is global::Microsoft.EntityFrameworkCore.Infrastructure.ICurrentDbContext current ? current.Context : null;

                    global::Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction = null;
                    if (db is not null && db.Database.CurrentTransaction is null)
                        transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

                    try
                    {
                        var listedCount = idsInOrder.Count;
                        if (listedCount > ReorderBatchThreshold)
                        {
                            // Shift all rows first in one parameter-free statement so large lists don't hit SQL IN limits
                            // when moving unlisted rows after the listed ones.
                            await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ExecuteUpdateAsync(
                                source,
                                setters => setters.SetProperty(e => e.SortOrder, e => e.SortOrder + listedCount),
                                cancellationToken).ConfigureAwait(false);
                        }

                        var batchSize = listedCount > ReorderBatchThreshold ? ReorderBatchSize : listedCount;
                        for (var batchStart = 0; batchStart < listedCount; batchStart += batchSize)
                        {
                            var batchCount = global::System.Math.Min(batchSize, listedCount - batchStart);
                            var batchIds = new TId[batchCount];
                            for (var i = 0; i < batchCount; i++)
                            {
                                batchIds[i] = idsInOrder[batchStart + i];
                            }

                            var sortOrderSelector = BuildSortOrderMappingExpression<TEntity, TId>(batchIds, batchStart);

                            await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ExecuteUpdateAsync(
                                global::System.Linq.Queryable.Where(source, e => global::System.Linq.Enumerable.Contains(batchIds, e.Id)),
                                setters => setters.SetProperty(e => e.SortOrder, sortOrderSelector),
                                cancellationToken).ConfigureAwait(false);
                        }

                        if (listedCount <= ReorderBatchThreshold)
                        {
                            // Rows of source that idsInOrder leaves out move after the listed ones, keeping their relative order, so no
                            // two rows end up with the same position.
                            var listedIds = global::System.Linq.Enumerable.ToArray(idsInOrder);
                            await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ExecuteUpdateAsync(
                                global::System.Linq.Queryable.Where(source, e => !global::System.Linq.Enumerable.Contains(listedIds, e.Id)),
                                setters => setters.SetProperty(e => e.SortOrder, e => e.SortOrder + listedCount),
                                cancellationToken).ConfigureAwait(false);
                        }

                        if (transaction is not null)
                            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        if (transaction is not null)
                            await transaction.DisposeAsync().ConfigureAwait(false);
                    }
                }

                /// <summary>
                /// Builds a lambda mapping each entity's id to its absolute sort order within the original
                /// idsInOrder list, using parameterized closure captures so EF Core caches one query plan per batch size.
                /// </summary>
                private static global::System.Linq.Expressions.Expression<global::System.Func<TEntity, int>> BuildSortOrderMappingExpression<TEntity, TId>(
                    TId[] batchIds, int batchStart)
                    where TEntity : global::Majal.IEntity<TId>
                {
                    var parameter = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
                    var idAccess = global::System.Linq.Expressions.Expression.Property(parameter, nameof(global::Majal.IEntity<TId>.Id));

                    // Nested Expression.Condition (rather than Expression.Switch) is used because EF Core's SQL
                    // translation of Expression.Switch inside SetProperty is not verified across providers;
                    // batching already bounds the nesting depth of each generated CASE expression.
                    var body = Parameter(batchStart + batchIds.Length - 1);

                    for (var i = batchIds.Length - 2; i >= 0; i--)
                    {
                        var isMatch = global::System.Linq.Expressions.Expression.Equal(idAccess, Parameter(batchIds[i]));
                        body = global::System.Linq.Expressions.Expression.Condition(isMatch, Parameter(batchStart + i), body);
                    }

                    return global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, int>>(body, parameter);
                }

                private static global::System.Linq.Expressions.Expression Parameter<T>(T value)
                {
                    global::System.Linq.Expressions.Expression<global::System.Func<T>> capture = () => value;
                    return capture.Body;
                }
            }
            """);

        return ToString();
    }
}
