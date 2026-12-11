using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("due_transfer_applications", "public")]
    internal IQueryable<DueTransferApplicationsResult> DueTransferApplications(
        DateTimeOffset? argument0) => FromExpression(() => DueTransferApplications(argument0));
}
