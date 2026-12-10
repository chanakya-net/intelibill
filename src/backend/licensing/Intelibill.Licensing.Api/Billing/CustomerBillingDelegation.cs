using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// The merchant billing delegation every customer billing route requires, and the no-store answers under its prefix.
/// </summary>
internal static class CustomerBillingDelegation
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

    /// <summary>Every answer under the merchant delegation prefix, refusals included, is no-store.</summary>
    internal static void UseCustomerBillingNoStore(this WebApplication app)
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
    }
}
