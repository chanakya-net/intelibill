using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Reads a page of the term's slots under the verified delegation.</summary>
public sealed class ReadCoverageSlotsQueryHandler(IBillingDelegationAccess access, ICoverageSlotAssignmentStore store)
{
    public Task<ErrorOr<CoverageSlotTermV1>> Handle(ReadCoverageSlotsQuery message, CancellationToken ct)
    {
        var (proof, account, term, page) = message;
        return access.ExecuteAsync<CoverageSlotTermV1>(proof, (_, token) => store.ReadAsync(account, term, page, token), ct);
    }
}
