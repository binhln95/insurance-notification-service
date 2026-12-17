using System.Linq.Expressions;

namespace NotificationService.Application.Common.Specifications;

/// <summary>
/// Base class for specifications. Derive from it and describe the query in the constructor:
/// <code>
/// public sealed class PendingNotificationsSpec : Specification&lt;Notification&gt;
/// {
///     public PendingNotificationsSpec() : base(n =&gt; n.Status == NotificationStatus.Pending) =&gt; AddOrderBy(n =&gt; n.CreatedAt);
/// }
/// </code>
/// </summary>
public abstract class Specification<T> : ISpecification<T>
{
    private readonly List<Expression<Func<T, object>>> _includes = [];
    private readonly List<OrderExpression<T>> _orderBy = [];

    protected Specification(Expression<Func<T, bool>>? criteria = null) => Criteria = criteria;

    public Expression<Func<T, bool>>? Criteria { get; private set; }

    public IReadOnlyList<Expression<Func<T, object>>> Includes => _includes;

    public IReadOnlyList<OrderExpression<T>> OrderBy => _orderBy;

    public int? Skip { get; private set; }

    public int? Take { get; private set; }

    public bool AsNoTracking { get; private set; }

    /// <summary>Adds a filter, combined with any existing one by AND.</summary>
    protected void Where(Expression<Func<T, bool>> criteria) =>
        Criteria = Criteria is null ? criteria : Criteria.AndAlso(criteria);

    protected void AddInclude(Expression<Func<T, object>> include) => _includes.Add(include);

    protected void AddOrderBy(Expression<Func<T, object?>> keySelector) => _orderBy.Add(new(keySelector, Descending: false));

    protected void AddOrderByDescending(Expression<Func<T, object?>> keySelector) => _orderBy.Add(new(keySelector, Descending: true));

    /// <summary>Returns page <paramref name="page"/> (1-based) of <paramref name="pageSize"/> rows.</summary>
    protected void ApplyPaging(int page, int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        Skip = (page - 1) * pageSize;
        Take = pageSize;
    }

    protected void ApplyNoTracking() => AsNoTracking = true;
}

internal static class ExpressionExtensions
{
    /// <summary>
    /// <c>left AND right</c> over a single parameter. The right-hand body is rebound to the left's parameter
    /// so EF Core sees one lambda rather than an <c>Invoke</c> it cannot translate.
    /// </summary>
    public static Expression<Func<T, bool>> AndAlso<T>(this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        var parameter = left.Parameters[0];
        var rightBody = new ReplaceParameter(right.Parameters[0], parameter).Visit(right.Body);
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(left.Body, rightBody), parameter);
    }

    /// <summary><c>left OR right</c> over a single parameter.</summary>
    public static Expression<Func<T, bool>> OrElse<T>(this Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
    {
        var parameter = left.Parameters[0];
        var rightBody = new ReplaceParameter(right.Parameters[0], parameter).Visit(right.Body);
        return Expression.Lambda<Func<T, bool>>(Expression.OrElse(left.Body, rightBody), parameter);
    }

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
