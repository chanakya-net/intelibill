using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    internal Task<StatementWriteContext> CreateStatementWriteAsync(
        CancellationToken cancellationToken) =>
        StatementWriteContext.CreateAsync(
            this,
            new DbContextOptionsBuilder<StatementWriteContext>().UseNpgsql(Database.GetDbConnection()).Options,
            cancellationToken);
}
