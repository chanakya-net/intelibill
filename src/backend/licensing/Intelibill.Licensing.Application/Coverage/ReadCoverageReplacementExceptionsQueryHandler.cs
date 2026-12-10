using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>Reads a page of the term's early replacement exceptions under the verified delegation.</summary>
public sealed class ReadCoverageReplacementExceptionsQueryHandler(
    IBillingDelegationAccess access, ICoverageReplacementExceptionStore store)
{
    public Task<ErrorOr<CoverageReplacementExceptionPreviewV1>> Handle(ReadCoverageReplacementExceptionsQuery message,
        CancellationToken ct)
    {
        var (proof, account, term, page) = message;
        return access.ExecuteAsync<CoverageReplacementExceptionPreviewV1>(proof,
            (_, token) => store.ReadCustomerAsync(account, term, page, token), ct);
    }
}
