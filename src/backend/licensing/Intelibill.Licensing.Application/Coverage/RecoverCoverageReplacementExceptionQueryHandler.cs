using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Recovers the caller's early replacement exception by its operation key under the verified delegation.</summary>
public sealed class RecoverCoverageReplacementExceptionQueryHandler(
    IBillingDelegationAccess access, ICoverageReplacementExceptionStore store)
{
    public Task<ErrorOr<CoverageReplacementExceptionV1>> Handle(RecoverCoverageReplacementExceptionQuery message,
        CancellationToken ct)
    {
        var (proof, account, term, key) = message;
        return access.ExecuteAsync<CoverageReplacementExceptionV1>(proof,
            (scope, token) => store.RecoverCustomerAsync(account, term, scope.ActorId, key, token), ct);
    }
}
