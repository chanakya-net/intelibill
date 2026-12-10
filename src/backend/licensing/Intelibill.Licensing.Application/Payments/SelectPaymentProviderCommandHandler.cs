using System.Security.Cryptography;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Payments;

/// <summary>
/// Selects the provider profile new payment attempts use, under live payment authority and recent MFA. An exact replay
/// answers with the saved receipt; a changed revision or an unavailable profile is refused.
/// </summary>
public sealed class SelectPaymentProviderCommandHandler(IPaymentProviderRoutingStore store, IPaymentProviderRegistry registry,
    IPaymentGatewayResolver gateways, ApplicationClock clock)
{
    public Task<ErrorOr<PaymentProviderSelectionReceipt>> Handle(SelectPaymentProviderCommand message, CancellationToken ct)
    {
        var (caller, request) = message;
        return store.InAuthorityAsync<PaymentProviderSelectionReceipt>(caller, true,
            (mfa, token) => SelectLockedAsync(caller, request, mfa, token), ct);
    }

    private async Task<ErrorOr<PaymentProviderSelectionReceipt>> SelectLockedAsync(AdminSessionCaller caller,
        SelectPaymentProvider? request, DateTimeOffset mfa, CancellationToken ct)
    {
        if (request is not
            {
                OperationKey: var key, ExpectedRevision: >= 0, ProfileId.Length: > 0 and <= 80, Reason.Length: >= 3 and <= 255,
            }
            || key == Guid.Empty || request.Reason.Trim().Length < 3)
            return Errors.PaymentProvider.Invalid;
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        var previous = await store.LockSelectionAsync(ct);
        if (await store.OperationAsync(key, ct) is { } prior)
            return prior.RequestHash == hash && prior.Receipt.AdminId == caller.AdminId
                ? prior.Receipt
                : Errors.Billing.OperationPayloadMismatch;
        if (previous.Revision != request.ExpectedRevision) return Errors.PaymentProvider.Changed;
        var matches = registry.Profiles().Where(p => p.Id == request.ProfileId).ToArray();
        if (matches is not [{ Available: true } profile] || gateways.ForPin(profile.Pin) is null)
            return Errors.PaymentProvider.ConfigurationUnavailable;
        var receipt = new PaymentProviderSelectionReceipt(1, key, caller.AdminId, mfa,
            BillingAccountRules.StorageInstant(clock.Time.GetUtcNow()), previous.Revision + 1, profile.Id, profile.Pin);
        return await store.SaveAsync(previous, hash, request.Reason, receipt, ct)
            ? receipt
            : Errors.PaymentProvider.ConfigurationUnavailable;
    }
}
