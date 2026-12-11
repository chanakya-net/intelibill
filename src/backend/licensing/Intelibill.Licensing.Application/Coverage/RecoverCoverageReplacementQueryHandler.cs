using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Recovers the caller's coverage replacement by its operation key under the verified delegation.</summary>
public sealed class RecoverCoverageReplacementQueryHandler(IBillingDelegationAccess access, ICoverageReplacementStore store)
{
    public Task<ErrorOr<CoverageReplacementV1>> Handle(RecoverCoverageReplacementQuery message, CancellationToken ct)
    {
        var (proof, account, term, key) = message;
        return access.ExecuteAsync<CoverageReplacementV1>(proof,
            (scope, token) => store.RecoverAsync(account, term, scope.ActorId, key, token), ct);
    }
}
