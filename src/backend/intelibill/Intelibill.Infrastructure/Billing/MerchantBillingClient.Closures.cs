using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class MerchantBillingClient
{
    public async Task<ErrorOr<ReopeningChoiceV1[]>> ReopeningTargetsAsync(MerchantBillingCaller caller, Guid shop, CancellationToken ct)
    {
        var review = await closures.PreviewAsync(caller, shop, ct);
        if (review.IsError)
        {
            return review.Errors;
        }

        var body = new ReopeningOwnerRequestV1(review.Value.AccountId, review.Value.AffiliationRequestId, null);
        return await ReadClosureAsync<ReopeningChoiceV1[]>(caller, new(ReopeningRequestsV1.Discover, HttpMethod.Post,
            ReopeningRequestsV1.Path(shop), null, JsonSerializer.SerializeToUtf8Bytes(body, Json)),
            choices => choices.Length <= 100 && choices.All(c => c is { Scope: "Shop" or "Account", ShopName.Length: > 0 } &&
                c.ClosureId != Guid.Empty && EntitlementSnapshotsV1.IsInstant(c.ClosedAt)), ct);
    }

    public async Task<ErrorOr<ReopeningConsentV1>> GiveReopeningConsentAsync(MerchantBillingCaller caller, Guid shop, Guid closure,
        ReopeningConsentInputV1 input, CancellationToken ct)
    {
        var review = await closures.PreviewAsync(caller, shop, ct);
        if (review.IsError)
        {
            return review.Errors;
        }

        var name = MerchantBillingDelegationV1.NormalizeAccountName(review.Value.OwnerName);
        if (name is null || name != MerchantBillingDelegationV1.NormalizeAccountName(input.DisplayName))
        {
            return Intelibill.Application.Common.Errors.Errors.Closure.OwnerProfileChanged;
        }

        var body = new ReopeningOwnerRequestV1(review.Value.AccountId, review.Value.AffiliationRequestId, input with { DisplayName = name },
            new(review.Value.MembershipId, review.Value.OwnerVersion));
        return await ReadClosureAsync<ReopeningConsentV1>(caller, new(ReopeningRequestsV1.Consent, HttpMethod.Post,
            $"{ReopeningRequestsV1.Path(shop)}/{closure:D}", null, JsonSerializer.SerializeToUtf8Bytes(body, Json)),
            receipt => BusinessReferences.IsValid(receipt.Reference, "CNS") && receipt.DisplayName == input.DisplayName?.Trim() &&
                EntitlementSnapshotsV1.IsInstant(receipt.ConsentedAt), ct);
    }

    public Task<ErrorOr<ShopClosureReviewV1>> PreviewAsync(MerchantBillingCaller caller, Guid shop, CancellationToken ct) =>
        closures.PreviewAsync(caller, shop, ct);

    public async Task<ErrorOr<ClosureSavedV1>> CloseAsync(MerchantBillingCaller caller, Guid shop,
        ShopClosureConfirmationV1 confirmation, CancellationToken ct)
    {
        var recorded = await closures.ConfirmAsync(caller, shop, confirmation, null, ct);
        if (recorded.IsError)
        {
            return recorded.Errors;
        }

        return await ReadClosureAsync<ClosureSavedV1>(caller, new(ShopClosuresV1.ShopAction, HttpMethod.Post,
            ShopClosuresV1.ShopPath(shop), null, JsonSerializer.SerializeToUtf8Bytes(recorded.Value.Request, Json)),
            saved => saved.Scope == "Shop"
                && saved.AccountId == recorded.Value.Request.AccountId && saved.OperationKey == confirmation.OperationKey &&
                saved.Shops is [var target] && target.ShopId == shop &&
                saved.FinancialTreatment == ShopClosuresV1.FinancialTreatment, ct);
    }

    private Task<ErrorOr<T>> ReadClosureAsync<T>(MerchantBillingCaller caller, BillingDelegationIntent intent,
        Func<T, bool> valid, CancellationToken ct) where T : class =>
        RunAsync<T>(caller, intent, ShopClosuresV1.BodyLimit, async (response, token) =>
        {
            var result = await ReadJsonAsync<T>(response, token);
            return result is not null && valid(result) ? result : Unavailable("InvalidClosureContract");
        }, ct);
}
