using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Majal;

namespace Majal
{
    /// <summary>
    /// The order of a page, key by key. The id is always the last key, so that no two rows share a place.
    /// </summary>
    public sealed class RowOrder<TRow>
    {
        internal List<OrderKey> Keys { get; } = [];

        /// <summary>Smallest first. See <see cref="Descending{TKey}"/> for what a key can be.</summary>
        public RowOrder<TRow> Ascending<TKey>(Expression<Func<TRow, TKey>> key) => Add(key, isDescending: false);

        /// <summary>
        /// Largest first. A key is a number, text, date, enum or id, or a value object of one. It cannot be null, since rows
        /// without it would be skipped: use a fallback, like <c>o => o.Weight ?? 0</c>.
        /// </summary>
        public RowOrder<TRow> Descending<TKey>(Expression<Func<TRow, TKey>> key) => Add(key, isDescending: true);

        private RowOrder<TRow> Add(LambdaExpression key, bool isDescending)
        {
            Keys.Add(OrderKey.Of(key, isDescending));
            return this;
        }
    }

    /// <summary>One key, as an expression over a plain value: what a value object holds, or the number of an enum.</summary>
    internal sealed record OrderKey(ParameterExpression Row, Expression Value, bool IsDescending)
    {
        public static OrderKey Of(LambdaExpression key, bool isDescending)
        {
            var value = key.Body;
            if (CanBeNull.In(value))
                throw new ArgumentException($"The key '{key}' can be null, and rows without it would be skipped. Order by a fallback, like 'o => o.Weight ?? 0'.");
            if (value.Type.IsEnum) value = Expression.Convert(value, Enum.GetUnderlyingType(value.Type));
            if (value.Type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValueObject<,>))) value = Expression.Property(value, "Value");
            return new OrderKey(key.Parameters[0], value, isDescending);
        }

        public Expression For(ParameterExpression row) => new Rename(Row, row).Visit(Value);
    }

    /// <summary>
    /// Whether a key can be null in the database. In C#, <c>o.Payment!.Amount</c> is never null; in SQL it is null whenever
    /// one of its links is. What has a fallback cannot be.
    /// </summary>
    internal sealed class CanBeNull : ExpressionVisitor
    {
        private static readonly ConcurrentDictionary<PropertyInfo, bool> Nullables = new();

        private bool _found;

        public static bool In(Expression key)
        {
            var visitor = new CanBeNull { _found = Nullable.GetUnderlyingType(key.Type) is not null };
            visitor.Visit(key);
            return visitor._found;
        }

        protected override Expression VisitMember(MemberExpression node)
        {
            _found |= node.Member is PropertyInfo property && Nullables.GetOrAdd(property, IsNullable);
            return base.VisitMember(node);
        }

        protected override Expression VisitBinary(BinaryExpression node)
        {
            if (node.NodeType != ExpressionType.Coalesce) return base.VisitBinary(node);
            Visit(node.Right);
            return node;
        }

        /// <summary>A condition is how to say it in longer words, so it is taken at its word.</summary>
        protected override Expression VisitConditional(ConditionalExpression node) => node;

        private static bool IsNullable(PropertyInfo property) =>
            Nullable.GetUnderlyingType(property.PropertyType) is not null
            || (!property.PropertyType.IsValueType && new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable);
    }

    internal sealed class Reference<T>(T value)
    {
        public T Value { get; } = value;
    }

    internal sealed class PagedRow<T>(object[] keys, T item)
    {
        public object[] Keys { get; } = keys;

        public T Item { get; } = item;
    }

    internal static class Cursor
    {
        public static string Write(object[] keys) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(keys)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>The keys in the cursor, or <see langword="null"/> when it was not made for this order.</summary>
        public static object[]? Read(string cursor, List<OrderKey> keys)
        {
            try
            {
                var base64 = cursor.Replace('-', '+').Replace('_', '/');
                var json = JsonSerializer.Deserialize<JsonElement[]>(Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '=')));
                if (json is null || json.Length != keys.Count) return null;
                object[] values = [.. json.Zip(keys, (value, key) => value.Deserialize(key.Value.Type)).OfType<object>()];
                return values.Length == keys.Count ? values : null;
            }
            catch (Exception exception) when (exception is FormatException or JsonException or InvalidOperationException)
            {
                return null;
            }
        }
    }
}

namespace Microsoft.EntityFrameworkCore
{
    public static class MajalPagingExtensions
    {
        /// <summary>
        /// Reads one page by the keys of its neighbours instead of counting rows, so late pages are as fast as the first and
        /// rows added in between do not shift it. Without an order, the newest come first.
        /// </summary>
        /// <returns>The page, or what is wrong with the request.</returns>
        public static async Task<Answer<Page<TItem>>> ToPageAsync<TRow, TItem>(this IQueryable<TRow> rows, PageRequest page,
            Func<RowOrder<TRow>, RowOrder<TRow>> order, Expression<Func<TRow, TItem>> select, CancellationToken cancellationToken = default)
            where TRow : class
        {
            if (page.Size is < 1 or > PageRequest.MaxSize) return new Invalid("size", "page_size", $"A page has 1 to {PageRequest.MaxSize} items.");
            if (page is { After: not null, Before: not null }) return new Invalid("before", "two_cursors", "Ask for what is after or before a cursor, not both.");

            var keys = order(new RowOrder<TRow>()).Keys;
            keys.Add(IdKey<TRow>(keys.Count == 0 || keys[^1].IsDescending));
            var isBackward = page.Before is not null;
            var cursor = page.After ?? page.Before;
            var query = rows;
            if (cursor is not null)
            {
                if (Cursor.Read(cursor, keys) is not { } from) return new Invalid(isBackward ? "before" : "after", "cursor", "This is not a cursor of these pages.");
                query = query.Where(Beyond<TRow>(keys, from, isBackward));
            }

            for (var i = 0; i < keys.Count; i++) query = OrderBy(query, keys[i], i == 0, keys[i].IsDescending != isBackward);
            var found = await query.Take(page.Size + 1).Select(Row(keys, select)).ToListAsync(cancellationToken);
            var hasMore = found.Count > page.Size;
            if (hasMore) found.RemoveAt(found.Count - 1);
            if (isBackward) found.Reverse();

            var (hasPrevious, hasNext) = isBackward ? (hasMore, true) : (cursor is not null, hasMore);
            return new Page<TItem>([.. found.Select(row => row.Item)],
                hasPrevious && found.Count > 0 ? Cursor.Write(found[0].Keys) : null,
                hasNext && found.Count > 0 ? Cursor.Write(found[^1].Keys) : null);
        }

        /// <summary>Reads one page, the newest first.</summary>
        public static Task<Answer<Page<TItem>>> ToPageAsync<TRow, TItem>(this IQueryable<TRow> rows, PageRequest page,
            Expression<Func<TRow, TItem>> select, CancellationToken cancellationToken = default)
            where TRow : class =>
            rows.ToPageAsync(page, static order => order, select, cancellationToken);

        private static OrderKey IdKey<TRow>(bool isDescending)
        {
            var row = Expression.Parameter(typeof(TRow), "row");
            return typeof(TRow).GetProperty("Id") is { } id
                ? OrderKey.Of(Expression.Lambda(Expression.Property(row, id), row), isDescending)
                : throw new InvalidOperationException($"{typeof(TRow).Name} has no Id, which pages need to tell equal rows apart.");
        }

        private static IQueryable<TRow> OrderBy<TRow>(IQueryable<TRow> rows, OrderKey key, bool isFirst, bool isDescending)
        {
            var method = (isFirst ? "OrderBy" : "ThenBy") + (isDescending ? "Descending" : "");
            return rows.Provider.CreateQuery<TRow>(Expression.Call(typeof(Queryable), method, [typeof(TRow), key.Value.Type],
                rows.Expression, Expression.Quote(Expression.Lambda(key.Value, key.Row))));
        }

        /// <summary><c>row => new PagedRow([key1, key2, ...], select(row))</c>.</summary>
        private static Expression<Func<TRow, PagedRow<TItem>>> Row<TRow, TItem>(List<OrderKey> keys, Expression<Func<TRow, TItem>> select)
        {
            var row = select.Parameters[0];
            var values = Expression.NewArrayInit(typeof(object), keys.Select(key => Expression.Convert(key.For(row), typeof(object))));
            return Expression.Lambda<Func<TRow, PagedRow<TItem>>>(Expression.New(typeof(PagedRow<TItem>).GetConstructors()[0], values, select.Body), row);
        }

        /// <summary><c>k1 beyond r1, or k1 = r1 and k2 beyond r2, or ...</c>, each in its own direction.</summary>
        private static Expression<Func<TRow, bool>> Beyond<TRow>(List<OrderKey> keys, object[] from, bool isBackward)
        {
            var row = Expression.Parameter(typeof(TRow), "row");
            Expression? any = null, equal = null;
            foreach (var (key, value) in keys.Zip(from))
            {
                var left = key.For(row);
                // A property of an object instead of a constant, so that EF Core sends it as a parameter.
                var right = Expression.Property(Expression.Constant(Activator.CreateInstance(typeof(Reference<>).MakeGenericType(left.Type), value)), "Value");
                var beyond = Compare(left, right, isGreater: key.IsDescending == isBackward);
                any = any is null ? beyond : Expression.OrElse(any, Expression.AndAlso(equal!, beyond));
                equal = equal is null ? Expression.Equal(left, right) : Expression.AndAlso(equal, Expression.Equal(left, right));
            }

            return Expression.Lambda<Func<TRow, bool>>(any!, row);
        }

        private static BinaryExpression Compare(Expression left, Expression right, bool isGreater)
        {
            if (left.Type == typeof(string))
            {
                left = Expression.Call(typeof(string), nameof(string.Compare), null, left, right);
                right = Expression.Constant(0);
            }

            return isGreater ? Expression.GreaterThan(left, right) : Expression.LessThan(left, right);
        }
    }
}
