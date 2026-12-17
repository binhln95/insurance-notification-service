using System.Linq.Expressions;

namespace NotificationService.Application.Common.Specifications;

/// <summary>
/// A named, reusable query over one aggregate type: filter, includes, ordering and paging.
/// The generic repository turns it into a database query, so use cases describe <em>what</em>
/// they need without depending on EF Core.
/// </summary>
public interface ISpecification<T>
{
    /// <summary>Filter; <c>null</c> matches every row.</summary>
    Expression<Func<T, bool>>? Criteria { get; }

    /// <summary>Navigations to load with the aggregate (owned children are loaded automatically).</summary>
    IReadOnlyList<Expression<Func<T, object>>> Includes { get; }

    /// <summary>Sort keys, applied in order (the first is the primary sort).</summary>
    IReadOnlyList<OrderExpression<T>> OrderBy { get; }

    int? Skip { get; }

    int? Take { get; }

    /// <summary>Read-only results: not tracked, so changes to them are not saved.</summary>
    bool AsNoTracking { get; }
}

public sealed record OrderExpression<T>(Expression<Func<T, object?>> KeySelector, bool Descending);
