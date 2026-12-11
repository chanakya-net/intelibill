using System.Linq.Expressions;

namespace Intelibill.Shared.Web.Persistence;

/// <summary>Builds a server-side scalar projection without reading any application or system table.</summary>
public static class SingleValueQuery
{
    private static readonly Expression<Func<IQueryable<int>>> Seed = CreateSeed();

    public static Expression<Func<IQueryable<TResult>>> Select<TResult>(Expression<Func<TResult>> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var selector = Expression.Lambda<Func<int, TResult>>(value.Body, Expression.Parameter(typeof(int), "seed"));
        var select = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Select),
                [typeof(int), typeof(TResult)],
                Seed.Body,
                Expression.Quote(selector));
        return Expression.Lambda<Func<IQueryable<TResult>>>(select);
    }

    private static Expression<Func<IQueryable<int>>> CreateSeed()
    {
        // Construct an inline collection expression, not a mutable or parameterized shared array.
        var values = Expression.NewArrayInit(typeof(int), Expression.Constant(0));
        var source = Expression.Call(typeof(Queryable), nameof(Queryable.AsQueryable), [typeof(int)], values);
        var item = Expression.Parameter(typeof(int), "seed");
        var identity = Expression.Lambda<Func<int, int>>(item, item);
        // Explicit ordering avoids relying on a provider-synthesized ordinal for the one inline value.
        var ordered = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.OrderBy),
                [typeof(int), typeof(int)],
                source,
                Expression.Quote(identity));
        return Expression.Lambda<Func<IQueryable<int>>>(ordered);
    }
}
