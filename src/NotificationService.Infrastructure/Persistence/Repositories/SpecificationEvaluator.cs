using System.Linq.Expressions;
using NotificationService.Application.Common.Specifications;
using Microsoft.EntityFrameworkCore;

namespace NotificationService.Infrastructure.Persistence.Repositories;

/// <summary>Turns an <see cref="ISpecification{T}"/> into an EF Core query.</summary>
internal static class SpecificationEvaluator
{
    /// <param name="applyPaging">
    /// <c>false</c> for counting: <c>Count</c> must see every matching row, not just one page.
    /// </param>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, ISpecification<T> specification, bool applyPaging = true)
        where T : class
    {
        if (specification.Criteria is not null)
        {
            query = query.Where(specification.Criteria);
        }

        query = specification.Includes.Aggregate(query, (current, include) => current.Include(include));

        query = ApplyOrdering(query, specification.OrderBy);

        if (applyPaging)
        {
            if (specification.Skip is { } skip)
            {
                query = query.Skip(skip);
            }

            if (specification.Take is { } take)
            {
                query = query.Take(take);
            }
        }

        if (specification.AsNoTracking)
        {
            query = query.AsNoTracking();
        }

        return query;
    }

    /// <summary>
    /// Sort keys are declared as <c>Func&lt;T, object?&gt;</c> so one list can hold keys of different types.
    /// For value-type keys C# inserts a boxing <c>Convert</c>, which EF Core cannot always translate,
    /// so each key is rebuilt as a lambda of its real type before calling <c>OrderBy</c>/<c>ThenBy</c>.
    /// </summary>
    private static IQueryable<T> ApplyOrdering<T>(IQueryable<T> query, IReadOnlyList<OrderExpression<T>> orderBy)
    {
        var first = true;
        foreach (var order in orderBy)
        {
            var body = order.KeySelector.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert
                ? convert.Operand
                : order.KeySelector.Body;
            var keySelector = Expression.Lambda(body, order.KeySelector.Parameters);

            var method = (first, order.Descending) switch
            {
                (true, false) => nameof(Queryable.OrderBy),
                (true, true) => nameof(Queryable.OrderByDescending),
                (false, false) => nameof(Queryable.ThenBy),
                (false, true) => nameof(Queryable.ThenByDescending),
            };

            var call = Expression.Call(
                typeof(Queryable), method, [typeof(T), body.Type], query.Expression, Expression.Quote(keySelector));
            query = query.Provider.CreateQuery<T>(call);
            first = false;
        }

        return query;
    }
}
