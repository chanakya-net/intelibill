using System.Linq.Expressions;
using Intelibill.Shared.Web.Persistence;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    internal IQueryable<TResult> SelectScalar<TResult>(
        Expression<Func<TResult>> value) => FromExpression(SingleValueQuery
        .Select(value));
}
