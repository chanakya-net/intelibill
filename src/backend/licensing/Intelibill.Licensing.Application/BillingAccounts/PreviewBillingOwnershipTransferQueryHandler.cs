using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads an ownership transfer proposal for its prospective owner.</summary>
public sealed class PreviewBillingOwnershipTransferQueryHandler(
    IBillingDelegationAccess access,
    IBillingOwnershipTransferStore store)
{
    public Task<ErrorOr<BillingOwnershipProposalV1>> Handle(PreviewBillingOwnershipTransferQuery message, CancellationToken ct) =>
        access.ExecuteAsync(message.Proof, (_, token) => store.PreviewAsync(message.Transfer, token), ct);
}
