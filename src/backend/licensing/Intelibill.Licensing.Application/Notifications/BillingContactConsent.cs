using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Notifications;

/// <summary>
/// Confirms a billing contact holder's opt-in from a standalone emailed proof, and owns the contact email rule the
/// delegated contact writes and the email options share. Contact consent never grants billing membership, login, or
/// shop data access.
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
            || !IsValidEmail(request.VerifiedEmail)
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

    public static bool IsValidEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        var trimmed = value.Trim();
        if (trimmed.Length is < 5 or > 254 || trimmed.Any(char.IsControl) || trimmed.Any(char.IsWhiteSpace))
            return false;
        var at = trimmed.IndexOf('@');
        return at > 0
            && at == trimmed.LastIndexOf('@')
            && at < trimmed.Length - 2
            && trimmed[(at + 1)..].Contains('.', StringComparison.Ordinal);
    }
}
