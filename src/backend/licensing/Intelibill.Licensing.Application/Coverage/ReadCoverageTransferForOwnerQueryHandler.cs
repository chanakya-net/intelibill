using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Reads a coverage transfer's terms for the transferred shop's owner under the verified actor-scoped delegation.</summary>
public sealed class ReadCoverageTransferForOwnerQueryHandler(IBillingDelegationAccess access, ICoverageTransferStore store)
{
    public Task<ErrorOr<CoverageTransferOwnerTermsV1>> Handle(ReadCoverageTransferForOwnerQuery message, CancellationToken ct)
    {
        var (proof, source, shop, transfer) = message;
        return access.ExecuteAsync<CoverageTransferOwnerTermsV1>(proof,
            (_, token) => store.OwnerReadAsync(source, shop, transfer, token), ct);
    }
}
