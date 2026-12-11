using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Antiforgery;

namespace Intelibill.Licensing.Api.Bootstrap;

/// <summary>
/// The setup origin, request token and setup budget before any proof is read. Public only so a controller can take it in
/// its constructor; every member stays internal.
/// </summary>
public sealed class BootstrapRequestGate(IBootstrapStore store, IAntiforgery antiforgery,
    IBootstrapRateBudget budget, TimeProvider clock, IHostEnvironment environment)
{
    internal async Task<IResult?> CheckAsync(HttpContext context, string origin, bool isResume)
    {
        if (!BootstrapHttp.MatchesHost(context, origin, environment))
        {
            return Refused(context);
        }

        var state = await store.ReadAsync(context.RequestAborted);
        if (!string.Equals(origin, state.AdminOrigin, StringComparison.Ordinal)
            || !await antiforgery.IsRequestValidAsync(context))
        {
            return Refused(context);
        }

        var now = clock.GetUtcNow();
        var retryAt = await budget.TakeAsync(isResume, now, context.RequestAborted);
        if (retryAt is null)
        {
            return null;
        }

        return BootstrapHttp.Throttled(context, retryAt.Value, now, Errors.Bootstrap.Throttled);
    }

    private static IResult Refused(HttpContext context) =>
        LicensingProblems.Problem(context, Errors.Bootstrap.RequestRejected);
}
