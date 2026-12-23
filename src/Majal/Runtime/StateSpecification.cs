using System.Linq.Expressions;

namespace Majal;

/// <summary>What another specification means, in one state only.</summary>
internal sealed class StateSpecification<TRow>(ISpecification<TRow> inner, string state) : ISpecification<TRow>
    where TRow : class, IRow
{
    public ISpecification<TRow> Inner => inner;

    public Expression<Func<TRow, bool>> Where
    {
        get
        {
            var where = inner.Where;
            var isInState = Expression.Equal(Expression.Property(where.Parameters[0], nameof(IRow.State)), Expression.Constant(state));
            return Expression.Lambda<Func<TRow, bool>>(Expression.AndAlso(isInState, where.Body), where.Parameters);
        }
    }
}
