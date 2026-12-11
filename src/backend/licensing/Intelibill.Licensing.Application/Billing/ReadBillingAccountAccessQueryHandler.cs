using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Billing;

/// <summary>Authorises the delegated actor's live access to the named billing account.</summary>
public sealed class ReadBillingAccountAccessQueryHandler(IBillingDelegationAccess access)
{
    public Task<ErrorOr<BillingAccountAccessV1>> Handle(ReadBillingAccountAccessQuery message, CancellationToken ct) =>
        access.AuthorizeAsync(message.Proof, ct);
}
