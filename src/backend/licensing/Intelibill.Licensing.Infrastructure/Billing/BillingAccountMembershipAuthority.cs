using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

/// <summary>
/// Licensing-owned membership check: the actor's active role in the account, locked FOR SHARE in the
/// delegation transaction so a concurrent removal waits until the use commits or rolls back.
/// </summary>
internal sealed class BillingAccountMembershipAuthority(LicensingDbContext db) : IBillingAccountDelegationAuthority
{

    public async Task<ErrorOr<Success>> AuthorizeAsync(
        Guid accountId,
        Guid actorId,
        string action,
        CancellationToken cancellationToken)
    {
        var roles = await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == accountId
                && persistedRow.MerchantUserId == actorId)
                && persistedRow.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)((int)BillingAccountMemberStatus
                    .Active)))
            .ForShare()
            .Select(persistedRow => (int)persistedRow.Role)
            .ToListAsync(cancellationToken);
        return roles is [var role]
                && BillingAccountRules.Allows((BillingAccountRole)role, action) ? Result.Success : Errors.Billing.AccountAccessDenied;
    }
}
