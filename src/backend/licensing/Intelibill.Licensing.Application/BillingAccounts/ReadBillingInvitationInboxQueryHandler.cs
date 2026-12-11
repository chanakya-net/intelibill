using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.BillingAccounts;

/// <summary>Reads one page of the delegated actor's invitation inbox.</summary>
public sealed class ReadBillingInvitationInboxQueryHandler(IBillingDelegationAccess access, IBillingInvitationStore store)
{
#pragma warning disable CA1062 // An early guard on message would change handler failure order.
    public Task<ErrorOr<BillingInvitationInboxV1>> Handle(ReadBillingInvitationInboxQuery message,
        CancellationToken cancellationToken) => access.ExecuteAsync<BillingInvitationInboxV1>(message.Proof,
        async (_, ct) => await store.InboxAsync(message.After, ct), cancellationToken);
#pragma warning restore CA1062
}
