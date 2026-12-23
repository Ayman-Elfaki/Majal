using System.Linq.Expressions;

namespace Majal;

/// <summary>What <see cref="LoadAttribute{TSpecification}"/> takes: an <see cref="ISpecification{TRow}"/>.</summary>
public interface ISpecification;

/// <summary>
/// Says which aggregates are meant, by what is in their rows. Write it as a record that holds the values it compares with, like
/// <c>record CouponWithCode(CouponCode Code) : ISpecification&lt;CouponRow&gt;</c>. A feature loads by it, a repository finds by
/// it, and a query filters by it.
/// </summary>
public interface ISpecification<TRow> : ISpecification
    where TRow : class, IRow
{
    Expression<Func<TRow, bool>> Where { get; }
}
