using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Lists the account's coverage transfers under the verified delegation.</summary>
public sealed class ListCustomerCoverageTransfersQueryHandler(IBillingDelegationAccess access, ICoverageTransferStore store)
{
    public Task<ErrorOr<CoverageTransferListV1>> Handle(ListCustomerCoverageTransfersQuery message, CancellationToken ct)
    {
        var (proof, account) = message;
        return access.ExecuteAsync<CoverageTransferListV1>(proof,
            (scope, token) => store.ListAsync(account, scope.ActorId, token), ct);
    }
}
