namespace Majal;

#nullable enable

/// <summary>Asks for a page of at most <paramref name="Size"/> rows after or before a cursor.</summary>
/// <param name="After">The previous page's <see cref="KeysetPage{T}.EndCursor"/>; the page follows it.</param>
/// <param name="Before">The following page's <see cref="KeysetPage{T}.StartCursor"/>; the page precedes it.</param>
/// <param name="Size">The most rows to return; at least 1.</param>
/// <param name="Last">Asks for the last page instead of the first. Ignored when a cursor is set.</param>
/// <param name="IncludeTotal">Also counts every row of the query, in one more query, into <see cref="KeysetPage{T}.TotalCount"/>.</param>
public sealed record KeysetRequest(string? After = null, string? Before = null, int Size = 20, bool Last = false, bool IncludeTotal = false)
{
    /// <summary>The first page of <paramref name="size"/> rows.</summary>
    public static KeysetRequest First(int size = 20) => new(Size: size);

    /// <summary>The last page of <paramref name="size"/> rows.</summary>
    public static KeysetRequest LastPage(int size = 20) => new(Size: size, Last: true);
}

/// <summary>A page of rows, whether more rows come before or after it, and the cursors at its two ends.</summary>
/// <param name="Items">The rows, in the requested order.</param>
/// <param name="HasPrevious">Whether a page was requested from a cursor (going forward) or rows remain before it (going back or for the last page).</param>
/// <param name="HasNext">Whether rows remain after it (going forward) or a page was requested from a cursor (going back); false for the last page.</param>
/// <param name="StartCursor">Pass as <see cref="KeysetRequest.Before"/> for the previous page; <see langword="null"/> when empty.</param>
/// <param name="EndCursor">Pass as <see cref="KeysetRequest.After"/> for the next page; <see langword="null"/> when empty.</param>
/// <param name="TotalCount">How many rows the whole query has, when the request asked for it; otherwise <see langword="null"/>.</param>
public sealed record KeysetPage<T>(
    global::System.Collections.Generic.IReadOnlyList<T> Items,
    bool HasPrevious,
    bool HasNext,
    string? StartCursor,
    string? EndCursor,
    int? TotalCount = null);

/// <summary>
/// The order of a keyset query, key by key. The entity's <c>Id</c> is always added as the last key, so the order
/// is total. With no keys the order is by id, newest first for UUID v7 ids.
/// </summary>
public sealed class KeysetOrder<TEntity>
{
    internal global::System.Collections.Generic.List<KeysetKey<TEntity>> Keys { get; } = [];

    /// <summary>Orders by <paramref name="key"/>, smallest first. See <see cref="Descending{TKey}"/> for what a key may be.</summary>
    public KeysetOrder<TEntity> Ascending<TKey>(global::System.Linq.Expressions.Expression<global::System.Func<TEntity, TKey>> key)
    {
        Keys.Add(KeysetKey<TEntity>.For(key, descending: false));
        return this;
    }

    /// <summary>
    /// Orders by <paramref name="key"/>, largest first. A key is a non-null column: a number, string, <c>Guid</c>,
    /// date, enum or Majal value object. A nullable column is refused; order by a fallback instead, such as
    /// <c>p =&gt; p.Weight ?? 0</c>.
    /// </summary>
    public KeysetOrder<TEntity> Descending<TKey>(global::System.Linq.Expressions.Expression<global::System.Func<TEntity, TKey>> key)
    {
        Keys.Add(KeysetKey<TEntity>.For(key, descending: true));
        return this;
    }
}

internal sealed class KeysetKey<TEntity>
{
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Reflection.PropertyInfo, bool> NullablePropertyCache = new();
    private static readonly global::System.Collections.Concurrent.ConcurrentDictionary<global::System.Type, (global::System.Type Type, global::System.Func<object?, object?> To, global::System.Func<object?, object?> From)> PrimitiveCache = new();

    private KeysetKey(
        global::System.Linq.Expressions.LambdaExpression selector,
        bool descending,
        bool isStringEnum,
        global::System.Func<global::System.Linq.IQueryable<TEntity>, bool, bool, global::System.Linq.IOrderedQueryable<TEntity>> orderBy,
        global::System.Func<object?, global::System.Linq.Expressions.Expression> parameter,
        global::System.Func<object?, object?> encode,
        global::System.Func<global::System.Text.Json.JsonElement, object?> decode)
    {
        Selector = selector;
        Descending = descending;
        IsStringEnum = isStringEnum;
        OrderBy = orderBy;
        Parameter = parameter;
        Encode = encode;
        Decode = decode;
    }

    public global::System.Linq.Expressions.LambdaExpression Selector { get; }
    public bool Descending { get; }
    public bool IsStringEnum { get; }
    public global::System.Func<global::System.Linq.IQueryable<TEntity>, bool, bool, global::System.Linq.IOrderedQueryable<TEntity>> OrderBy { get; }
    public global::System.Func<object?, global::System.Linq.Expressions.Expression> Parameter { get; }
    public global::System.Func<object?, object?> Encode { get; }
    public global::System.Func<global::System.Text.Json.JsonElement, object?> Decode { get; }

    public static KeysetKey<TEntity> For<TKey>(global::System.Linq.Expressions.Expression<global::System.Func<TEntity, TKey>> key, bool descending)
    {
        if (key is null) throw new global::System.ArgumentNullException(nameof(key));
        RefuseNullable(key);

        var isStringEnum = IsStringStoredEnum<TKey>(key);
        var (primitive, toPrimitive, fromPrimitive) = Primitive<TKey>();
        return new KeysetKey<TEntity>(
            key,
            descending,
            isStringEnum,
            (query, first, desc) => first
                ? (desc ? global::System.Linq.Queryable.OrderByDescending(query, key) : global::System.Linq.Queryable.OrderBy(query, key))
                : (desc ? global::System.Linq.Queryable.ThenByDescending((global::System.Linq.IOrderedQueryable<TEntity>)query, key)
                        : global::System.Linq.Queryable.ThenBy((global::System.Linq.IOrderedQueryable<TEntity>)query, key)),
            value => global::System.Linq.Expressions.Expression.Property(
                global::System.Linq.Expressions.Expression.Constant(new KeysetValue<TKey>((TKey)value!)),
                nameof(KeysetValue<TKey>.Value)),
            value => toPrimitive(value),
            element => fromPrimitive(global::System.Text.Json.JsonSerializer.Deserialize(element, primitive)));
    }

    // SQL sorts nulls first or last depending on the database, and a null never compares, so a nullable key would
    // skip or repeat rows. Refuse it while building the query rather than lose rows silently.
    private static void RefuseNullable<TKey>(global::System.Linq.Expressions.Expression<global::System.Func<TEntity, TKey>> key)
    {
        var nullable = global::System.Nullable.GetUnderlyingType(typeof(TKey)) is not null
                       || key.Body is global::System.Linq.Expressions.MemberExpression { Member: global::System.Reflection.PropertyInfo property }
                       && !typeof(TKey).IsValueType
                       && NullablePropertyCache.GetOrAdd(property, static p =>
                           new global::System.Reflection.NullabilityInfoContext().Create(p).ReadState == global::System.Reflection.NullabilityState.Nullable);
        if (nullable)
            throw new global::System.ArgumentException(
                $"The keyset key '{key}' can be null, which would skip or repeat rows. Order by a non-null fallback instead, such as 'x => x.Value ?? 0'.",
                nameof(key));
    }

    private static bool IsStringStoredEnum<TKey>(global::System.Linq.Expressions.LambdaExpression selector)
    {
        var enumType = typeof(TKey);
        if (!enumType.IsEnum) return false;
        if (global::System.Attribute.IsDefined(enumType, typeof(global::System.FlagsAttribute))) return false;
        if (global::System.Attribute.IsDefined(enumType, typeof(StoredAsNumberAttribute))) return false;
        if (selector.Body is global::System.Linq.Expressions.MemberExpression { Member: { } member } &&
            global::System.Attribute.IsDefined(member, typeof(StoredAsNumberAttribute)))
            return false;
        return true;
    }

    // Cursors store each key as JSON. Majal value objects are stored as their primitive value and rebuilt with Create.
    private static (global::System.Type Type, global::System.Func<object?, object?> To, global::System.Func<object?, object?> From) Primitive<TKey>() =>
        PrimitiveCache.GetOrAdd(typeof(TKey), static keyType =>
        {
            foreach (var contract in keyType.GetInterfaces())
            {
                if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(IValueObject<>)) continue;

                var primitive = contract.GetGenericArguments()[0];
                var valueProperty = contract.GetProperty(nameof(IValueObject<object>.Value))!;
                var create = keyType.GetMethod("Create", global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.Static, null, [primitive], null)
                             ?? throw new global::System.InvalidOperationException($"{keyType.Name} has no static Create({primitive.Name}) to rebuild it from a cursor.");

                var objParam = global::System.Linq.Expressions.Expression.Parameter(typeof(object), "v");
                var getValue = global::System.Linq.Expressions.Expression.Lambda<global::System.Func<object?, object?>>(
                    global::System.Linq.Expressions.Expression.Condition(
                        global::System.Linq.Expressions.Expression.Equal(objParam, global::System.Linq.Expressions.Expression.Constant(null, typeof(object))),
                        global::System.Linq.Expressions.Expression.Constant(null, typeof(object)),
                        global::System.Linq.Expressions.Expression.Convert(
                            global::System.Linq.Expressions.Expression.Property(
                                global::System.Linq.Expressions.Expression.Convert(objParam, contract),
                                valueProperty),
                            typeof(object))),
                    objParam).Compile();

                var primParam = global::System.Linq.Expressions.Expression.Parameter(typeof(object), "p");
                var invokeCreate = global::System.Linq.Expressions.Expression.Lambda<global::System.Func<object?, object?>>(
                    global::System.Linq.Expressions.Expression.Convert(
                        global::System.Linq.Expressions.Expression.Call(
                            create,
                            global::System.Linq.Expressions.Expression.Convert(primParam, primitive)),
                        typeof(object)),
                    primParam).Compile();

                return (primitive, getValue, invokeCreate);
            }

            return (keyType, static v => v, static p => p);
        });
}

internal sealed class KeysetValue<T>(T value)
{
    public T Value { get; } = value;
}

/// <summary>A row of a keyset page with the key values its cursor is made from.</summary>
internal sealed class KeysetRow<T>(object?[] keys, T item)
{
    public static readonly global::System.Reflection.ConstructorInfo Constructor = typeof(KeysetRow<T>).GetConstructors()[0];
    public object?[] Keys { get; } = keys;
    public T Item { get; } = item;
}

/// <summary>Keyset pagination for Majal entities.</summary>
public static class MajalKeysetExtensions
{
    /// <summary>
    /// Reads one page of <paramref name="source"/> in the order <paramref name="order"/> builds, after or before the
    /// cursor in <paramref name="request"/>, projected with <paramref name="select"/> in the same query.
    /// </summary>
    /// <exception cref="DomainException">A cursor is not one this method made (code <c>invalid_cursor</c>).</exception>
    /// <exception cref="global::System.ArgumentException">A key can be null, or both cursors are set.</exception>
    public static async global::System.Threading.Tasks.Task<KeysetPage<TOut>> ToKeysetPageAsync<TEntity, TOut>(
        this global::System.Linq.IQueryable<TEntity> source,
        KeysetRequest request,
        global::System.Action<KeysetOrder<TEntity>>? order,
        global::System.Linq.Expressions.Expression<global::System.Func<TEntity, TOut>> select,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class
    {
        if (source is null) throw new global::System.ArgumentNullException(nameof(source));
        if (request is null) throw new global::System.ArgumentNullException(nameof(request));
        if (select is null) throw new global::System.ArgumentNullException(nameof(select));
        if (request.Size < 1) throw new global::System.ArgumentOutOfRangeException(nameof(request), "The page size must be at least 1.");
        if (request.After is not null && request.Before is not null)
            throw new global::System.ArgumentException("Set either After or Before, not both.", nameof(request));

        var keysetOrder = new KeysetOrder<TEntity>();
        order?.Invoke(keysetOrder);
        var keys = keysetOrder.Keys;
        var idDescending = keys.Count == 0 || keys[keys.Count - 1].Descending;
        keys.Add(IdKey<TEntity>(idDescending));

        var cursor = request.After ?? request.Before;
        var last = cursor is null && request.Last;
        var backward = last || request.Before is not null;
        var query = source;
        if (cursor is not null)
            query = global::System.Linq.Queryable.Where(query, Beyond(keys, Decode(keys, cursor), backward));

        for (var i = 0; i < keys.Count; i++)
            query = keys[i].OrderBy(query, i == 0, keys[i].Descending != backward);

        var rows = await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            global::System.Linq.Queryable.Select(global::System.Linq.Queryable.Take(query, request.Size + 1), Row(keys, select)),
            cancellationToken).ConfigureAwait(false);

        var more = rows.Count > request.Size;
        if (more) rows.RemoveAt(rows.Count - 1);
        if (backward) rows.Reverse();

        var items = global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select(rows, r => r.Item));
        var start = rows.Count == 0 ? null : Encode(keys, rows[0].Keys);
        var end = rows.Count == 0 ? null : Encode(keys, rows[rows.Count - 1].Keys);
        int? total = request.IncludeTotal
            ? await global::Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(source, cancellationToken).ConfigureAwait(false)
            : null;

        return backward
            ? new KeysetPage<TOut>(items, HasPrevious: more, HasNext: !last, start, end, total)
            : new KeysetPage<TOut>(items, HasPrevious: cursor is not null, HasNext: more, start, end, total);
    }

    /// <summary>Reads one page of entities; see the overload with a projection.</summary>
    public static global::System.Threading.Tasks.Task<KeysetPage<TEntity>> ToKeysetPageAsync<TEntity>(
        this global::System.Linq.IQueryable<TEntity> source,
        KeysetRequest request,
        global::System.Action<KeysetOrder<TEntity>>? order = null,
        global::System.Threading.CancellationToken cancellationToken = default)
        where TEntity : class =>
        source.ToKeysetPageAsync(request, order, static e => e, cancellationToken);

    private static class IdKeyCache<TEntity>
    {
        public static readonly KeysetKey<TEntity>? Ascending = Build(descending: false);
        public static readonly KeysetKey<TEntity>? Descending = Build(descending: true);

        private static KeysetKey<TEntity>? Build(bool descending)
        {
            var id = typeof(TEntity).GetProperty("Id");
            if (id is null) return null;

            var method = typeof(MajalKeysetExtensions)
                .GetMethod(nameof(IdKeyOf), global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(typeof(TEntity), id.PropertyType);
            return (KeysetKey<TEntity>)method.Invoke(null, [id, descending])!;
        }
    }

    private static KeysetKey<TEntity> IdKey<TEntity>(bool descending) =>
        (descending ? IdKeyCache<TEntity>.Descending : IdKeyCache<TEntity>.Ascending)
        ?? throw new global::System.InvalidOperationException($"{typeof(TEntity).Name} has no Id property to break ties with.");

    private static KeysetKey<TEntity> IdKeyOf<TEntity, TId>(global::System.Reflection.PropertyInfo id, bool descending)
    {
        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        return KeysetKey<TEntity>.For(
            global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, TId>>(
                global::System.Linq.Expressions.Expression.Property(entity, id), entity),
            descending);
    }

    // e => new KeysetRow<TOut>(new object[] { k1(e), ..., e.Id }, select(e))
    private static global::System.Linq.Expressions.Expression<global::System.Func<TEntity, KeysetRow<TOut>>> Row<TEntity, TOut>(
        global::System.Collections.Generic.List<KeysetKey<TEntity>> keys,
        global::System.Linq.Expressions.Expression<global::System.Func<TEntity, TOut>> select)
    {
        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        var values = global::System.Linq.Expressions.Expression.NewArrayInit(typeof(object),
            global::System.Linq.Enumerable.Select(keys, k => (global::System.Linq.Expressions.Expression)global::System.Linq.Expressions.Expression.Convert(
                new ParameterSwap(k.Selector.Parameters[0], entity).Visit(k.Selector.Body)!, typeof(object))));
        var item = new ParameterSwap(select.Parameters[0], entity).Visit(select.Body)!;
        return global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, KeysetRow<TOut>>>(
            global::System.Linq.Expressions.Expression.New(KeysetRow<TOut>.Constructor, values, item), entity);
    }

    private static string Encode<TEntity>(global::System.Collections.Generic.List<KeysetKey<TEntity>> keys, object?[] values)
    {
        var primitives = new object?[keys.Count];
        for (var i = 0; i < keys.Count; i++) primitives[i] = keys[i].Encode(values[i]);
        var json = global::System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(primitives);
        return global::System.Convert.ToBase64String(json).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static object?[] Decode<TEntity>(global::System.Collections.Generic.List<KeysetKey<TEntity>> keys, string cursor)
    {
        try
        {
            var base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            using var document = global::System.Text.Json.JsonDocument.Parse(global::System.Convert.FromBase64String(base64));
            var elements = document.RootElement;
            if (elements.ValueKind != global::System.Text.Json.JsonValueKind.Array || elements.GetArrayLength() != keys.Count)
                throw new global::System.FormatException("The cursor does not match the page order.");

            var values = new object?[keys.Count];
            for (var i = 0; i < keys.Count; i++)
            {
                values[i] = keys[i].Decode(elements[i])
                            ?? throw new global::System.FormatException("A cursor key is null.");
            }

            return values;
        }
        catch (global::System.Exception exception) when (exception is global::System.FormatException
                                                             or global::System.Text.Json.JsonException
                                                             or global::System.InvalidOperationException
                                                             or global::System.Reflection.TargetInvocationException)
        {
            throw new DomainException("The page cursor is not valid.", "invalid_cursor");
        }
    }

    // (k1 beyond r1) or (k1 = r1 and k2 beyond r2) or ..., where "beyond" follows each key's direction.
    private static global::System.Linq.Expressions.Expression<global::System.Func<TEntity, bool>> Beyond<TEntity>(
        global::System.Collections.Generic.List<KeysetKey<TEntity>> keys, object?[] reference, bool backward)
    {
        var entity = global::System.Linq.Expressions.Expression.Parameter(typeof(TEntity), "e");
        global::System.Linq.Expressions.Expression? any = null;
        global::System.Linq.Expressions.Expression? equalSoFar = null;

        for (var i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            var left = new ParameterSwap(key.Selector.Parameters[0], entity).Visit(key.Selector.Body)!;
            var right = key.Parameter(reference[i]);
            var beyond = Compare(left, right, reference[i], greater: key.Descending == backward, isStringEnum: key.IsStringEnum);
            var clause = equalSoFar is null ? beyond : global::System.Linq.Expressions.Expression.AndAlso(equalSoFar, beyond);
            any = any is null ? clause : global::System.Linq.Expressions.Expression.OrElse(any, clause);

            var equal = global::System.Linq.Expressions.Expression.Equal(left, right);
            equalSoFar = equalSoFar is null ? equal : global::System.Linq.Expressions.Expression.AndAlso(equalSoFar, equal);
        }

        return global::System.Linq.Expressions.Expression.Lambda<global::System.Func<TEntity, bool>>(any!, entity);
    }

    private static global::System.Linq.Expressions.Expression Compare(
        global::System.Linq.Expressions.Expression left,
        global::System.Linq.Expressions.Expression right,
        object? referenceValue,
        bool greater,
        bool isStringEnum)
    {
        if (left.Type.IsEnum)
        {
            if (isStringEnum)
            {
                left = global::System.Linq.Expressions.Expression.Call(left, typeof(object).GetMethod(nameof(object.ToString))!);
                var rightText = referenceValue?.ToString() ?? string.Empty;
                right = global::System.Linq.Expressions.Expression.Property(
                    global::System.Linq.Expressions.Expression.Constant(new KeysetValue<string>(rightText)),
                    nameof(KeysetValue<string>.Value));
            }
            else
            {
                var number = global::System.Enum.GetUnderlyingType(left.Type);
                left = global::System.Linq.Expressions.Expression.Convert(left, number);
                right = global::System.Linq.Expressions.Expression.Convert(right, number);
            }
        }

        if (left.Type == typeof(string))
        {
            var compare = global::System.Linq.Expressions.Expression.Call(
                typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!, left, right);
            var zero = global::System.Linq.Expressions.Expression.Constant(0);
            return greater
                ? global::System.Linq.Expressions.Expression.GreaterThan(compare, zero)
                : global::System.Linq.Expressions.Expression.LessThan(compare, zero);
        }

        try
        {
            // Majal value objects define < and >, which EF Core translates on the converted column.
            return greater
                ? global::System.Linq.Expressions.Expression.GreaterThan(left, right)
                : global::System.Linq.Expressions.Expression.LessThan(left, right);
        }
        catch (global::System.InvalidOperationException exception)
        {
            throw new global::System.InvalidOperationException(
                $"A keyset key of type {left.Type.Name} needs the < and > operators. Order by a scalar column or a Majal value object instead.",
                exception);
        }
    }

    private sealed class ParameterSwap(
        global::System.Linq.Expressions.ParameterExpression from,
        global::System.Linq.Expressions.ParameterExpression to) : global::System.Linq.Expressions.ExpressionVisitor
    {
        protected override global::System.Linq.Expressions.Expression VisitParameter(global::System.Linq.Expressions.ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }
}
