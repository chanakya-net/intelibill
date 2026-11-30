using Intelibill.Licensing.Api.Realtime;
using Microsoft.AspNetCore.Http.Connections;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Payments;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;

namespace Intelibill.Licensing.Api.Reporting;

internal static class BillingLookupEndpoints
{
    internal static void MapProviderLookups(this WebApplication app)
    {
        app.MapHub<FinanceUpdatesHub>("/api/admin/live/finance", options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            options.CloseOnAuthenticationExpiration = true;
        }).RequireAuthorization(ProviderSessions.StatusPolicy)
            .RequireAuthorization(policy => policy.RequireClaim(ProviderSessions.CapabilityClaim, "billing"));
        var group = app.MapGroup("/api/admin").RequireAuthorization(ProviderSessions.StatusPolicy);
        group.MapPost("/lookups/descriptors", DescriptorsAsync);
        group.MapPost("/lookups/billing-accounts", (HttpContext ctx, AdminSignInHttp http, BillingLookupQuery service) =>
            ReadAsync(ctx, http, service, "accounts", null));
        group.MapPost("/accounts/{account:guid}/lookups/orders", (HttpContext ctx, AdminSignInHttp http,
            BillingLookupQuery service, Guid account) => ReadAsync(ctx, http, service, "orders", account));
        group.MapPost("/accounts/{account:guid}/lookups/shops", (HttpContext ctx, AdminSignInHttp http,
            BillingLookupQuery service, Guid account) => ReadAsync(ctx, http, service, "shops", account));
    }

    private static async Task<IResult> DescriptorsAsync(HttpContext context, AdminSignInHttp http, BillingLookupQuery service)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await CatalogueDraftEndpoints.AcceptAsync(context, http) is { } refused)
            return refused;
        if (AdminManualPaymentEndpoints.Caller(context) is not { } caller)
            return AdminManualPaymentEndpoints.SessionEnded(context);
        var body = await CatalogueDraftEndpoints.ReadAsync<BillingDescriptorRequest>(context, 16384);
        return body.Refusal ?? AdminManualPaymentEndpoints.Respond(context,
            await service.DescriptorsAsync(caller, body.Value, context.RequestAborted));
    }

    private static async Task<IResult> ReadAsync(HttpContext context, AdminSignInHttp http, BillingLookupQuery service,
        string kind, Guid? account)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (await CatalogueDraftEndpoints.AcceptAsync(context, http) is { } refused)
            return refused;
        if (AdminManualPaymentEndpoints.Caller(context) is not { } caller)
            return AdminManualPaymentEndpoints.SessionEnded(context);
        var body = await CatalogueDraftEndpoints.ReadAsync<BillingLookupRequestV1>(context, BillingLookupsV1.MaxRequestBytes);
        return body.Refusal ?? AdminManualPaymentEndpoints.Respond(context,
            await service.ProviderAsync(caller, kind, account, body.Value, context.RequestAborted));
    }

    internal static void MapCustomerLookup(this WebApplication app, AuthorizationPolicy policy) =>
        app.MapPost(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/lookups/orders", MerchantAsync)
            .RequireAuthorization(policy);

    private static async Task<IResult> MerchantAsync(HttpContext context, Guid account, BillingLookupQuery service,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var proof = context.Features.Get<VerifiedBillingDelegation>();
        if (proof?.AccountId != account || !CustomerBillingEndpoints.MatchesBinding(context.Request, proof,
            BillingLookupsV1.History, HttpMethods.Post, BillingLookupsV1.Path(account)) ||
            await CustomerBillingAccountEndpoints.ReadBoundBodyAsync<MerchantOrderLookupV1>(
                context.Request, proof, BillingLookupsV1.MaxRequestBytes, ct) is not { } body)
            return CustomerBillingEndpoints.Problem(context, StatusCodes.Status401Unauthorized, BillingDelegationErrors.Invalid);
        var page = await service.MerchantAsync(proof, body, ct);
        return page.IsError ? CustomerBillingEndpoints.Failure(context, page.FirstError) : Results.Ok(page.Value);
    }
}
