using System.Linq.Expressions;

namespace CSharPN.Core;

/// <summary>
/// Finds every <see cref="Var{T}"/> instance referenced by an expression tree, without
/// evaluating the expression itself. Captured locals appear as field accesses on a closure
/// constant, model fields as member accesses on <c>this</c>; both are resolved here.
/// </summary>
internal sealed class VarCollector : ExpressionVisitor
{
    private readonly List<IVar> _vars = [];

    public static IReadOnlyList<IVar> Collect(Expression expression)
    {
        var c = new VarCollector();
        c.Visit(expression);
        return c._vars;
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        if (typeof(IVar).IsAssignableFrom(node.Type))
        {
            if (TryEvaluate(node) is IVar v)
            {
                // A captured local, a field of the model or a static field: the member is
                // the C# symbol holding the variable, which names it unless it has a name.
                if (node.Member is System.Reflection.FieldInfo or System.Reflection.PropertyInfo)
                    v.NameFromSymbol(node.Member.Name);
                Add(v);
            }
            return node;
        }
        return base.VisitMember(node);
    }

    protected override Expression VisitConstant(ConstantExpression node)
    {
        if (node.Value is IVar v) Add(v);
        return base.VisitConstant(node);
    }

    private void Add(IVar v)
    {
        if (!_vars.Any(x => ReferenceEquals(x, v))) _vars.Add(v);
    }

    private static object? TryEvaluate(Expression e)
    {
        try { return Expression.Lambda(e).Compile().DynamicInvoke(); }
        catch { return null; }
    }
}
