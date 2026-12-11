using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Antiforgery;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// Exact provider origin, browser authority and request token before any budget or write, and the provider origin the
/// acceptance routes answer for. Public only so a controller can take it in its constructor; every member stays
/// internal.
/// </summary>
public sealed class InvitationRequestGate(IAdminInvitationStore store, IAntiforgery antiforgery, IBootstrapRateBudget budget,
    TimeProvider clock, IHostEnvironment environment)
{
    internal Task<string?> ReadProviderOriginAsync(HttpContext context) =>
        store.FindProviderOriginAsync(context.RequestAborted);

    internal async Task<IResult?> CheckAsync(HttpContext context, string providerOrigin, bool isAcceptance)
    {
        if (!BootstrapHttp.MatchesHost(context, providerOrigin, environment)
            || !string.Equals(context.Request.Headers.Origin.ToString(), providerOrigin, StringComparison.Ordinal)
            || !await antiforgery.IsRequestValidAsync(context))
        {
            return Refused(context);
        }

        var now = clock.GetUtcNow();
        var retryAt = await budget.TakeInvitationAsync(isAcceptance, now, context.RequestAborted);
        return retryAt is null ? null : BootstrapHttp.Throttled(context, retryAt.Value, now, Errors.Admin.Throttled);
    }

    internal static IResult Refused(HttpContext context) =>
        LicensingProblems.Problem(context, Errors.Admin.RequestRejected);
}
