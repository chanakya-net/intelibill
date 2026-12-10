using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Records a standalone proof through <see cref="BillingContactConsentHandler"/>, which keeps the checks and the clock
/// for its other callers.
/// </summary>
public sealed class ConfirmBillingContactProofCommandHandler(BillingContactConsentHandler consent)
{
    public Task<ErrorOr<BillingContactV1>> Handle(ConfirmBillingContactProofCommand message, CancellationToken ct) =>
        consent.ConfirmStandaloneProofAsync(message.Account, message.Contact, message.Request, ct);
}
