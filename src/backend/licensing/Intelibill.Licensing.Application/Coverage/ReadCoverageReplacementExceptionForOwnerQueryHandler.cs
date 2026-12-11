using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Reads an early replacement exception for the shop owner under the verified actor-scoped delegation.</summary>
public sealed class ReadCoverageReplacementExceptionForOwnerQueryHandler(
    IBillingDelegationAccess access, ICoverageReplacementExceptionStore store)
{
    public Task<ErrorOr<CoverageReplacementExceptionV1>> Handle(ReadCoverageReplacementExceptionForOwnerQuery message,
        CancellationToken ct)
    {
        var (proof, account, shop, exceptionId) = message;
        return access.ExecuteAsync<CoverageReplacementExceptionV1>(proof,
            (_, token) => store.OwnerReadAsync(account, shop, exceptionId, token), ct);
    }
}
