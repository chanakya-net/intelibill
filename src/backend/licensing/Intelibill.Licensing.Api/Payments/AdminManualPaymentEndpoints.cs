using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Application.AdminIdentities;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// The provider payment routes' shared request steps: the caller with its pinned console session, the ended-session
/// answer and the no-store result.
/// </summary>
internal static class AdminManualPaymentEndpoints
{
    internal static AdminSessionCaller? Caller(HttpContext context)
    {
        var caller = ProviderSessions.ReadCaller(context.User);
        return !context.Request.Headers.TryGetValue("X-Admin-Session", out var header) ||
            Guid.TryParse(header.ToString(), out var id) && id == caller?.SessionId ? caller : null;
    }

    internal static IResult SessionEnded(HttpContext context) =>
        CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);

    internal static IResult Respond<T>(HttpContext context, ErrorOr<T> result, int status = 200)
    {
        context.Response.Headers.CacheControl = "no-store";
        return result.IsError
            ? CatalogueDraftEndpoints.Problem(context, result.FirstError)
            : Results.Json(result.Value, statusCode: status);
    }
}
