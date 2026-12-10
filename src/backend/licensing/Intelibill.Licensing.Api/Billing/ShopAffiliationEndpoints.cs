using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using static Intelibill.Licensing.Api.Billing.MerchantDelegationRequest;

namespace Intelibill.Licensing.Api.Billing;

internal static class ShopAffiliationEndpoints
{
    internal static void MapShopAffiliations(this WebApplication app, AuthorizationPolicy policy)
    {
        const string path = MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/affiliations";
        app.MapGet(path, ListAsync).RequireAuthorization(policy);
        app.MapPost(path, RequestAsync).RequireAuthorization(policy);
        app.MapGet(path + "/{shop:guid}/{request:guid}/owner", OwnerReadAsync).RequireAuthorization(policy);
    }

    private static async Task<IResult> ListAsync(HttpContext context, Guid account, ShopAffiliationHandlers handlers, CancellationToken ct)
    {
        var proof = ReadProof(context, account, ShopAffiliationsV1.Read, "GET", ShopAffiliationsV1.AccountPath(account));
        return proof is null ? Invalid(context) : Respond(context, await handlers.ListAsync(proof, account, ct));
    }

    private static async Task<IResult> RequestAsync(HttpContext context, Guid account, ShopAffiliationHandlers handlers, CancellationToken ct)
    {
        var proof = ReadProof(context, account, ShopAffiliationsV1.Request, "POST", ShopAffiliationsV1.AccountPath(account));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<RequestShopAffiliationV1>(
                context.Request, proof, 1024, ct) is not { } request)
            return Invalid(context);

        return Respond(context, await handlers.RequestAsync(proof, account, request, ct), StatusCodes.Status201Created);
    }

    private static async Task<IResult> OwnerReadAsync(HttpContext context, Guid account, Guid shop, Guid request,
        ShopAffiliationHandlers handlers, CancellationToken ct)
    {
        var proof = ReadProof(context, null, ShopAffiliationsV1.OwnerRead, "GET", ShopAffiliationsV1.OwnerPath(account, shop, request));
        return proof is null ? Invalid(context) : Respond(context, await handlers.ReadForOwnerAsync(proof, account, shop, request, ct));
    }
}
