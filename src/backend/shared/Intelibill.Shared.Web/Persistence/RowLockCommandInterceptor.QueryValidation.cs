using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;

namespace Intelibill.Shared.Web.Persistence;

public sealed partial class RowLockCommandInterceptor
{
    public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
    {
        var tags = new LockTagFinder();
        tags.Visit(queryExpression);
        if (tags.Count == 0)
        {
            return queryExpression;
        }

        var source = queryExpression;
        var sourceTags = 0;
        while (source is MethodCallExpression call)
        {
            if (!SupportsLocking(call.Method.Name))
            {
                throw new InvalidOperationException("Row-lock tags require a single-table, non-aggregate query without joins or includes.");
            }

            if (IsLockTag(call))
            {
                sourceTags++;
            }

            source = call.Arguments[0];
        }

        if (source is not EntityQueryRootExpression root
            || root.GetType() != typeof(EntityQueryRootExpression)
            || root.EntityType.GetTableName() is null
            || sourceTags != tags.Count)
        {
            throw new InvalidOperationException("Row-lock tags must belong to the outer base-table query.");
        }

        return queryExpression;
    }

    private static bool SupportsLocking(string method) => method is
        nameof(Queryable.Where) or nameof(Queryable.Select) or nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending)
        or nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending) or nameof(Queryable.Take) or nameof(Queryable.Skip)
        or nameof(Queryable.First) or nameof(Queryable.FirstOrDefault) or nameof(Queryable.Single) or nameof(Queryable.SingleOrDefault)
        or nameof(EntityFrameworkQueryableExtensions.TagWith) or nameof(EntityFrameworkQueryableExtensions.AsTracking)
        or nameof(EntityFrameworkQueryableExtensions.AsNoTracking)
        or nameof(EntityFrameworkQueryableExtensions.AsNoTrackingWithIdentityResolution);

    private static bool IsLockTag(MethodCallExpression call) =>
        call.Method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
        && call.Method.Name == nameof(EntityFrameworkQueryableExtensions.TagWith)
        && call.Arguments[1] is ConstantExpression { Value: string tag }
        && tag is RowLockQueryableExtensions.UpdateTag or RowLockQueryableExtensions.ShareTag
            or RowLockQueryableExtensions.NoKeyUpdateTag or RowLockQueryableExtensions.SkipLockedTag;

    private sealed class LockTagFinder : ExpressionVisitor
    {
        internal int Count { get; private set; }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (IsLockTag(node))
            {
                Count++;
            }

            return base.VisitMethodCall(node);
        }
    }
}
