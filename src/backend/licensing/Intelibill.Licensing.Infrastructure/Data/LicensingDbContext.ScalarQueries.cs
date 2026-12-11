using System.Linq.Expressions;
using Intelibill.Shared.Web.Persistence;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    internal IQueryable<TResult> SelectScalar<TResult>(
        Expression<Func<TResult>> value) => FromExpression(SingleValueQuery
        .Select(value));
}
