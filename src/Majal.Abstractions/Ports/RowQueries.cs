namespace Majal;

/// <summary>How the persistence in use brings back the rows of hidden states.</summary>
internal interface IHiddenRows
{
    IQueryable<TRow> Include<TRow>(IQueryable<TRow> rows)
        where TRow : class;
}

public static class RowQueries
{
    internal static IHiddenRows? Hidden { get; set; }

    /// <summary>Also finds aggregates in hidden states, like deleted ones. What the caller may see stays limited.</summary>
    public static IQueryable<TRow> IncludeHidden<TRow>(this IQueryable<TRow> rows)
        where TRow : class, IRow =>
        Hidden?.Include(rows) ?? rows;

    /// <summary>The rows that the specification means.</summary>
    public static IQueryable<TRow> Where<TRow>(this IQueryable<TRow> rows, ISpecification<TRow> specification)
        where TRow : class, IRow =>
        rows.Where(specification.Where);
}
