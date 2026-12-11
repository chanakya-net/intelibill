using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Reads a coverage replacement for the shop owner under the verified actor-scoped delegation.</summary>
public sealed class ReadCoverageReplacementForOwnerQueryHandler(IBillingDelegationAccess access, ICoverageReplacementStore store)
{
    public Task<ErrorOr<CoverageReplacementV1>> Handle(ReadCoverageReplacementForOwnerQuery message, CancellationToken ct)
    {
        var (proof, account, shop, replacement) = message;
        return access.ExecuteAsync<CoverageReplacementV1>(proof,
            (_, token) => store.OwnerAsync(account, shop, replacement, token), ct);
    }
}
