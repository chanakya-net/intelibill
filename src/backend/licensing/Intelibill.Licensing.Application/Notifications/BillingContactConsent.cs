using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Confirms a billing contact holder's opt-in from a standalone emailed proof. Contact consent never grants billing
/// membership, login, or shop data access.
/// </summary>
public sealed class BillingContactConsentHandler(IBillingContactStore store, TimeProvider clock)
{
    public Task<ErrorOr<BillingContactV1>> ConfirmStandaloneProofAsync(
        Guid accountId,
        Guid contactId,
        ConfirmBillingContactConsentRequestV1 request,
        CancellationToken ct)
    {
        if (accountId == Guid.Empty
            || contactId == Guid.Empty
            || request.OperationKey == Guid.Empty
            || !BillingContactEmailRule.IsValidEmail(request.VerifiedEmail)
            || string.IsNullOrWhiteSpace(request.ProofToken))
        {
            return Task.FromResult<ErrorOr<BillingContactV1>>(NotificationErrors.ContactInvalid);
        }

        return store.ConfirmStandaloneProofAsync(
            accountId,
            contactId,
            request,
            BillingAccountRules.StorageInstant(clock.GetUtcNow()),
            ct);
    }
}
