using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// The provider console routes' shared request steps: the caller with its pinned console session, the ended-session
/// answer and the no-store result.
/// </summary>
internal static class ProviderConsoleRequests
{
    internal static AdminSessionCaller? Caller(HttpContext context)
    {
        var caller = ProviderSessions.ReadCaller(context.User);
        return !context.Request.Headers.TryGetValue("X-Admin-Session", out var header) ||
            Guid.TryParse(header.ToString(), out var id) && id == caller?.SessionId ? caller : null;
    }

    internal static IResult SessionEnded(HttpContext context) =>
        LicensingProblems.Problem(context, Errors.Admin.SessionEnded);

    internal static IResult Respond<T>(HttpContext context, ErrorOr<T> result, int status = 200)
    {
        context.Response.Headers.CacheControl = "no-store";
        return result.IsError
            ? LicensingProblems.Problem(context, result.FirstError)
            : Results.Json(result.Value, statusCode: status);
    }
}
