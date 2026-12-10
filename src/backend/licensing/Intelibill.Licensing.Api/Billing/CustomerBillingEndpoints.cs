using ErrorOr;
using Intelibill.Licensing.Api.Documents;
using Intelibill.Licensing.Api.Restrictions;
using Intelibill.Licensing.Api.Payments;
using Intelibill.Licensing.Api.Refunds;
using Intelibill.Licensing.Api.Subscriptions;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Notifications;
using Intelibill.Licensing.Api.Status;
using Intelibill.Licensing.Api.Trials;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.PublicErrors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;

namespace Intelibill.Licensing.Api.Billing;

internal static class CustomerBillingEndpoints
{
    /// <summary>The named form of <see cref="Delegation"/>, for a controller's <c>[Authorize]</c>.</summary>
    internal const string DelegationPolicy = "CustomerBillingDelegation";

    /// <summary>A caller the merchant billing delegation scheme authenticated: every customer billing route requires it.</summary>
    private static readonly AuthorizationPolicy Delegation =
        new AuthorizationPolicyBuilder(MerchantBillingDelegationAuthentication.SchemeName).RequireAuthenticatedUser().Build();

    internal static void AddCustomerBillingAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, MerchantBillingDelegationAuthentication>(
            MerchantBillingDelegationAuthentication.SchemeName, _ => { });
        services.AddAuthorizationBuilder().AddPolicy(DelegationPolicy, Delegation);
    }

    internal static void MapCustomerBilling(this WebApplication app)
    {
        app.UseWhen(context => context.Request.Path.StartsWithSegments(MerchantBillingDelegationV1.InternalPrefix),
            branch => branch.Use(async (context, next) =>
            {
                context.Response.OnStarting(static state =>
                {
                    ((HttpResponse)state).Headers.CacheControl = "no-store";
                    return Task.CompletedTask;
                }, context.Response);
                await next(context);
            }));
        var policy = Delegation;
        app.MapGet(MerchantBillingDelegationV1.InternalPrefix + "/accounts/{accountId:guid}/access", GetAccessAsync)
            .RequireAuthorization(policy);
        app.MapCustomerBillingAccounts(policy);
        app.MapCustomerCatalogue(policy);
        app.MapBillingInvitations(policy);
        app.MapBillingMembers(policy);
        app.MapOwnershipTransfers(policy);
        app.MapShopAffiliations(policy);
        app.MapCoverageSlots(policy);
        app.MapCoverageReplacements(policy);
        app.MapCoverageReplacementExceptions(policy);
        app.MapCoverageTransfers(policy);
        app.MapCustomerSubscriptionStatus(policy);
        app.MapCustomerLicenseNotices(policy);
        app.MapCustomerSubscriptionCancellation(policy);
        app.MapCustomerClosures(policy);
        app.MapAffiliationDelivery();
        app.MapShopTrials(policy);
        app.MapCustomerCheckout(policy);
        app.MapCustomerPayments(policy);
        app.MapCustomerBillingDocuments(policy);
        app.MapCustomerCapacityChangeQuotes(policy);
        app.MapCustomerCapacityReductions(policy);
        app.MapCustomerRefundRequests(policy);
    }

    private static async Task<IResult> GetAccessAsync(
        HttpContext context, Guid accountId, IBillingDelegationAccess access, CancellationToken cancellationToken)
    {
        var request = context.Request;
        var delegation = context.Features.Get<VerifiedBillingDelegation>();
        if (delegation is null || !MatchesRequest(request, accountId, delegation))
            return Problem(context, StatusCodes.Status401Unauthorized, BillingDelegationErrors.Invalid);

        var result = await access.AuthorizeAsync(delegation, cancellationToken);
        if (!result.IsError)
            return Results.Ok(result.Value);

        return Failure(context, result.FirstError);
    }

    internal static IResult Failure(HttpContext context, Error error)
    {
        var status = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status503ServiceUnavailable,
        };
        return Problem(context, status, error);
    }

    private static bool MatchesRequest(HttpRequest request, Guid accountId, VerifiedBillingDelegation delegation) =>
        accountId == delegation.AccountId &&
        MatchesBinding(request, delegation, MerchantBillingDelegationV1.ReadAccount, HttpMethods.Get,
            MerchantBillingDelegationV1.AccountAccessPath(accountId)) &&
        request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true &&
        request.ContentLength is null or 0 && !request.Headers.ContainsKey("Transfer-Encoding") &&
        delegation.BodySha256 == MerchantBillingDelegationV1.EmptyBodySha256;

    /// <summary>The request is exactly the action, method and path the assertion names, with its request ID.</summary>
    internal static bool MatchesBinding(HttpRequest request, VerifiedBillingDelegation delegation, string action,
        string method, string path)
    {
        var requestIds = request.Headers[MerchantBillingDelegationV1.RequestIdHeader];
        var rawTarget = request.HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget;
        return requestIds.Count == 1 && Guid.TryParseExact(requestIds[0], "D", out var requestId) &&
            requestId == delegation.RequestId && delegation.Action == action &&
            delegation.Method == method && request.Method == method &&
            delegation.Path == path && request.Path.Value == path && !request.PathBase.HasValue && !request.QueryString.HasValue &&
            (string.IsNullOrEmpty(rawTarget) || rawTarget == path);
    }

    internal static IResult Problem(HttpContext context, int status, Error error) =>
        Results.Json(new PublicError(status, error.Code, error.Description, SafeTraceId.Resolve(context)),
            statusCode: status, contentType: "application/problem+json");
}
