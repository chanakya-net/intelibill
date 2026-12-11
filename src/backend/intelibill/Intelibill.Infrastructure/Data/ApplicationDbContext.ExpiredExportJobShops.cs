using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("expired_export_job_shops", "public")]
    internal IQueryable<ExpiredExportJobShopsResult> ExpiredExportJobShops(
        DateTimeOffset? argument0,
        Guid? argument1) => FromExpression(() => ExpiredExportJobShops(argument0, argument1));
}
