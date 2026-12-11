using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Antiforgery;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// The prepared setup origin the authenticator enrollment routes answer for, and their origin and request token check
/// before any enrollment is read. Public only so a controller can take it in its constructor; every member stays
/// internal.
/// </summary>
public sealed class MfaEnrollmentGate(IBootstrapStore bootstrap, IAntiforgery antiforgery, IHostEnvironment environment)
{
    internal async Task<string?> ReadAdminOriginAsync(HttpContext context) =>
        (await bootstrap.ReadAsync(context.RequestAborted)).AdminOrigin;

    internal async Task<bool> IsValidRequestAsync(HttpContext context)
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (!BootstrapHttp.MatchesHost(context, origin, environment))
        {
            return false;
        }

        var state = await bootstrap.ReadAsync(context.RequestAborted);
        return string.Equals(origin, state.AdminOrigin, StringComparison.Ordinal)
            && await antiforgery.IsRequestValidAsync(context);
    }

    internal static IResult Rejected(HttpContext context) =>
        LicensingProblems.Problem(context, Errors.Mfa.RequestRejected);
}
