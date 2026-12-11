using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads one page of the ownership transfers addressed to the delegated actor.</summary>
public sealed class ReadBillingOwnershipInboxQueryHandler(IBillingDelegationAccess access, IBillingOwnershipTransferStore store)
{
#pragma warning disable CA1062 // An early guard on message would change handler failure order.
    public Task<ErrorOr<BillingOwnershipInboxV1>> Handle(ReadBillingOwnershipInboxQuery message, CancellationToken ct) =>
        access.ExecuteAsync<BillingOwnershipInboxV1>(message.Proof,
            async (_, token) => await store.InboxAsync(message.After, token), ct);
#pragma warning restore CA1062
}
