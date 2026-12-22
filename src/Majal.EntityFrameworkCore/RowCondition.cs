using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Majal;

/// <summary>
/// Checks a condition that is written for the database on a row in memory. What a state does not have is null in its row. The
/// database takes that in its stride, where C# would throw: whatever is read from null is null, and it is neither more, less nor
/// alike to anything. EF Core sees to it that the opposite of such a comparison is then true. A list that is not there is an
/// empty one, and what an empty one does not have, like its greatest, is null.
/// </summary>
internal sealed class RowCondition : ExpressionVisitor
{
    private readonly IModel _model;

    private RowCondition(IModel model) => _model = model;

    public static Func<TRow, bool> Compile<TRow>(Expression<Func<TRow, bool>> condition, IModel model) =>
        ((Expression<Func<TRow, bool>>)new RowCondition(model).Visit(condition)).Compile(preferInterpretation: true);

    // What was visited has its type from the source, or the nullable one in place of a value type.

    protected override Expression VisitLambda<T>(Expression<T> node) => Expression.Lambda<T>(Settle(Visit(node.Body)!, node.Body.Type), node.Parameters);

    protected override Expression VisitMember(MemberExpression node)
    {
        if (node.Expression is null) return node;
        var instance = Visit(node.Expression)!;
        if (Nullable.GetUnderlyingType(node.Expression.Type) is not null) return node.Member.Name == "Value" ? instance : node.Update(instance);
        var value = Reading([(instance, node.Expression.Type, instance is not ParameterExpression)], values => node.Update(values[0]));
        return IsLength(node.Member) && !IsOfScalars(node.Expression) ? Settle(value, node.Type) : value;
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        // The compiler prefers the search in a span, which an expression cannot run. EF Core goes back to the one in a sequence too.
        if (node.Method.DeclaringType == typeof(MemoryExtensions) && node.Method.Name == nameof(MemoryExtensions.Contains)
            && node.Arguments[0] is MethodCallExpression { Method.Name: "op_Implicit", Arguments: [var items] } && node.Arguments.ElementAtOrDefault(2) is null or ConstantExpression { Value: null })
            return Visit(Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [node.Arguments[1].Type], items, node.Arguments[1]));

        if (node.Method.Name == "get_Item" && node.Object is { Type: { IsGenericType: true } list } && list.GetGenericTypeDefinition() == typeof(List<>))
            return Visit(Expression.Call(typeof(Enumerable), nameof(Enumerable.ElementAt), list.GetGenericArguments(), node.Object, node.Arguments[0]));
        if (node.Method.DeclaringType == typeof(Enumerable)) return VisitSequence(node);

        var arguments = node.Arguments.Select(a => Visit(a)!).ToList();
        if (node.Object is null) return Reading([.. arguments.Select((a, i) => (a, node.Arguments[i].Type, false))], values => node.Update(null, values));

        var instance = Visit(node.Object)!;
        if (node.Method.Name == nameof(Equals) && arguments.Count == 1)
            return Expression.Call(typeof(object), nameof(object.Equals), null, Expression.Convert(instance, typeof(object)), Expression.Convert(arguments[0], typeof(object)));
        var isText = node.Method.DeclaringType == typeof(string);
        return Reading([(instance, node.Object.Type, true), .. arguments.Select((a, i) => (a, node.Arguments[i].Type, isText))], values => node.Update(values[0], values[1..]));
    }

    private Expression VisitSequence(MethodCallExpression node)
    {
        // EF Core asks for the length of a list of scalars, and null has none. It counts anything else.
        if (node.Method.Name == nameof(Enumerable.Count) && node.Arguments is [var counted] && IsOfScalars(counted))
            return Reading([(Visit(counted)!, counted.Type, true)], values => node.Update(null, values));

        var type = node.Method.GetParameters()[0].ParameterType;
        var source = Visit(node.Arguments[0])!;
        // What another of these methods returns is always there.
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(IEnumerable<>) || source is MethodCallExpression { Object: null })
            return With(source);

        var items = Expression.Variable(type);
        var none = Expression.NewArrayInit(type.GetGenericArguments()[0]);
        return Expression.Block([items], Expression.Assign(items, Expression.Coalesce(Expression.Convert(source, type), Expression.Convert(none, type))), With(items));

        Expression With(Expression sequence)
        {
            var rest = node.Arguments.Skip(1).Select(a => (Visit(a)!, a.Type, false));
            return Reading([(sequence, sequence.Type, false), .. rest], values =>
            {
                var answer = node.Update(null, values);
                Expression? has = node.Method.Name switch
                {
                    nameof(Enumerable.Max) or nameof(Enumerable.Min) or nameof(Enumerable.Average) => Of(nameof(Enumerable.Any), values[0]),
                    nameof(Enumerable.First) or nameof(Enumerable.Last) => Of(nameof(Enumerable.Any), values),
                    nameof(Enumerable.ElementAt) when values[1].Type == typeof(int) => Expression.GreaterThan(Of(nameof(Enumerable.Count), values[0]), values[1]),
                    _ => null,
                };
                return has is null ? answer : Expression.Condition(has, Lift(answer), Expression.Default(Lifted(answer.Type)));
            });
        }

        Expression Of(string method, params Expression[] values) => Expression.Call(typeof(Enumerable), method, [node.Method.GetGenericArguments() is [var item, ..] ? item : type.GetGenericArguments()[0]], values);
    }

    private static bool IsLength(MemberInfo member) => member.Name == "Count" && member.DeclaringType is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(List<>);

    private bool IsOfScalars(Expression list) =>
        list is MemberExpression { Expression: { } owner } member && _model.FindEntityType(owner.Type)?.FindProperty(member.Member.Name) is { IsPrimitiveCollection: true };

    protected override Expression VisitBinary(BinaryExpression node)
    {
        var (left, right) = (Visit(node.Left)!, Visit(node.Right)!);
        if (node.NodeType == ExpressionType.Coalesce) return Expression.Coalesce(left, right, node.Conversion);
        if (node.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse) (left, right) = (Settle(left, node.Left.Type), Settle(right, node.Right.Type));
        if (left.Type == node.Left.Type && right.Type == node.Right.Type) return node.Update(left, node.Conversion, right);
        return Expression.MakeBinary(node.NodeType, Lift(left), Lift(right), liftToNull: node.Type != typeof(bool), node.Method);
    }

    protected override Expression VisitUnary(UnaryExpression node)
    {
        if (node.NodeType == ExpressionType.Quote) return base.VisitUnary(node);
        var operand = Visit(node.Operand)!;
        if (node.NodeType == ExpressionType.Not) return node.Update(Settle(operand, node.Operand.Type));
        var type = Nullable.GetUnderlyingType(operand.Type) is not null ? Lifted(node.Type) : node.Type;
        return Expression.MakeUnary(node.NodeType, operand, type, node.Method);
    }

    protected override Expression VisitConditional(ConditionalExpression node)
    {
        var (yes, no) = (Visit(node.IfTrue)!, Visit(node.IfFalse)!);
        if (yes.Type != no.Type) (yes, no) = (Lift(yes), Lift(no));
        return Expression.Condition(Settle(Visit(node.Test)!, node.Test.Type), yes, no);
    }

    protected override Expression VisitNew(NewExpression node) =>
        Reading([.. node.Arguments.Select(a => (Visit(a)!, a.Type, false))], node.Update);

    protected override Expression VisitNewArray(NewArrayExpression node) =>
        node.NodeType == ExpressionType.NewArrayInit ? node.Update(node.Expressions.Select(e => Settle(Visit(e)!, e.Type))) : base.VisitNewArray(node);

    /// <summary>Uses the inputs once they are all there; without one that is needed, it is null.</summary>
    /// <param name="inputs">Each with its type in the source, and whether null will not do for it.</param>
    private static Expression Reading(List<(Expression Value, Type Type, bool IsNeeded)> inputs, Func<Expression[], Expression> use)
    {
        var (held, steps, values) = (new List<ParameterExpression>(), new List<Expression>(), new List<Expression>());
        Expression? areThere = null;
        foreach (var (value, type, isNeeded) in inputs)
        {
            var isLifted = value.Type != type && type.IsValueType && Nullable.GetUnderlyingType(value.Type) == type;
            if (!isLifted && (!isNeeded || value.Type.IsValueType))
            {
                values.Add(value);
                continue;
            }

            var variable = Expression.Variable(value.Type);
            held.Add(variable);
            steps.Add(Expression.Assign(variable, value));
            values.Add(isLifted ? Expression.Property(variable, "Value") : variable);
            Expression isThere = isLifted ? Expression.Property(variable, "HasValue") : Expression.ReferenceNotEqual(variable, Expression.Constant(null));
            areThere = areThere is null ? isThere : Expression.AndAlso(areThere, isThere);
        }

        if (areThere is null) return use([.. values]);
        var result = Lift(use([.. values]));
        return Expression.Block(held, [.. steps, Expression.Condition(areThere, result, Expression.Default(result.Type))]);
    }

    private static Type Lifted(Type type) => type.IsValueType && Nullable.GetUnderlyingType(type) is null ? typeof(Nullable<>).MakeGenericType(type) : type;

    private static Expression Lift(Expression value) => Lifted(value.Type) is var type && type != value.Type ? Expression.Convert(value, type) : value;

    private static Expression Settle(Expression value, Type type) => value.Type == type || !type.IsValueType ? value : Expression.Call(value, "GetValueOrDefault", null);
}
