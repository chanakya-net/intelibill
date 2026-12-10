using ErrorOr;
using Intelibill.Licensing.Api.Documents;
using Intelibill.Licensing.Api.Restrictions;
using Intelibill.Licensing.Api.Payments;
using Intelibill.Licensing.Api.Refunds;
using Intelibill.Licensing.Api.Subscriptions;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Api.Status;
using Intelibill.Licensing.Api.Trials;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.PublicErrors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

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
        app.MapCustomerBillingAccounts(Delegation);
        app.MapCustomerCatalogue(Delegation);
        app.MapBillingInvitations(Delegation);
        app.MapBillingMembers(Delegation);
        app.MapOwnershipTransfers(Delegation);
        app.MapShopAffiliations(Delegation);
        app.MapCoverageSlots(Delegation);
        app.MapCoverageReplacements(Delegation);
        app.MapCoverageReplacementExceptions(Delegation);
        app.MapCoverageTransfers(Delegation);
        app.MapCustomerSubscriptionStatus(Delegation);
        app.MapCustomerSubscriptionCancellation(Delegation);
        app.MapCustomerClosures(Delegation);
        app.MapAffiliationDelivery();
        app.MapShopTrials(Delegation);
        app.MapCustomerCheckout(Delegation);
        app.MapCustomerPayments(Delegation);
        app.MapCustomerBillingDocuments(Delegation);
        app.MapCustomerCapacityChangeQuotes(Delegation);
        app.MapCustomerCapacityReductions(Delegation);
        app.MapCustomerRefundRequests(Delegation);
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

    internal static IResult Problem(HttpContext context, int status, Error error) =>
        Results.Json(new PublicError(status, error.Code, error.Description, SafeTraceId.Resolve(context)),
            statusCode: status, contentType: "application/problem+json");
}
