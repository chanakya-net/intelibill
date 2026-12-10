using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Recovers the caller's consent decision by its operation key under the verified delegation.</summary>
public sealed class RecoverCoverageTransferConsentQueryHandler(IBillingDelegationAccess access, ICoverageTransferStore store)
{
    public Task<ErrorOr<CoverageTransferV1>> Handle(RecoverCoverageTransferConsentQuery message, CancellationToken ct)
    {
        var (proof, account, transfer, purpose, key) = message;
        return access.ExecuteAsync<CoverageTransferV1>(proof,
            (scope, token) => store.RecoverDecisionAsync(account, scope.ActorId, transfer, purpose, key, token), ct);
    }
}
