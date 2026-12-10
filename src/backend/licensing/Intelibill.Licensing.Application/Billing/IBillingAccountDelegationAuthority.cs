using ErrorOr;

namespace Intelibill.Licensing.Application.Billing;

public interface IBillingAccountDelegationAuthority
{
    /// <summary>
    /// Check the current actor, account and action using the caller's scoped licensing DbContext.
    /// Hold the membership lock in its existing transaction until the caller commits or rolls back.
    /// The account and actor candidate scope is already set for RLS. Missing authority must fail closed.
    /// </summary>
    Task<ErrorOr<Success>> AuthorizeAsync(Guid accountId, Guid actorId, string action, CancellationToken cancellationToken);
}
