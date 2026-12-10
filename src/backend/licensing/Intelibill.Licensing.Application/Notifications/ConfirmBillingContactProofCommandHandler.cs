using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Confirms a billing contact holder's opt-in from a standalone emailed proof. Contact consent never grants billing
/// membership, login, or shop data access.
/// </summary>
public sealed class ConfirmBillingContactProofCommandHandler(IBillingContactStore store, SubscriptionStatusClocks clocks)
{
    public Task<ErrorOr<BillingContactV1>> Handle(ConfirmBillingContactProofCommand message, CancellationToken ct)
    {
        var (accountId, contactId, request) = message;
        if (accountId == Guid.Empty
            || contactId == Guid.Empty
            || request.OperationKey == Guid.Empty
            || !BillingContactEmailRule.IsValidEmail(request.VerifiedEmail)
            || string.IsNullOrWhiteSpace(request.ProofToken))
        {
            return Task.FromResult<ErrorOr<BillingContactV1>>(Errors.Notifications.ContactInvalid);
        }

        return store.ConfirmStandaloneProofAsync(
            accountId,
            contactId,
            request,
            BillingAccountRules.StorageInstant(clocks.Status.GetUtcNow()),
            ct);
    }
}
