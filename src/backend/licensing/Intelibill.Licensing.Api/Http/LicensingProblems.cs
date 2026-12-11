using ErrorOr;
using Intelibill.Shared.Web.PublicErrors;

namespace Intelibill.Licensing.Api.Http;

/// <summary>
/// The problem answers that several licensing features share. The provider console answers carry the request's trace
/// identifier and answer an unlisted error kind with 400. The merchant-facing answers carry <see cref="SafeTraceId"/>
/// and answer an unlisted error kind with 503. Keep the two families apart: merging them changes answers.
/// </summary>
internal static class LicensingProblems
{
    internal static IResult Problem(HttpContext context, int status, string code, string title) =>
        Results.Json(new PublicError(status, code, title, context.TraceIdentifier),
            statusCode: status, contentType: "application/problem+json");

    /// <summary>A catalogue error at a status its kind does not map to, such as a gate's 413.</summary>
    internal static IResult Problem(HttpContext context, int status, Error error) =>
        Problem(context, status, error.Code, error.Description);

    internal static IResult Problem(HttpContext context, Error error) =>
        Problem(context, error.Type switch
        {
            ErrorType.Unauthorized => 401,
            ErrorType.Forbidden => 403,
            ErrorType.NotFound => 404,
            ErrorType.Conflict => 409,
            ErrorType.Failure => 503,
            _ => 400,
        }, error.Code, error.Description);

    internal static IResult MerchantFailure(HttpContext context, Error error)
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
        return MerchantProblem(context, status, error);
    }

    internal static IResult MerchantProblem(HttpContext context, int status, Error error) =>
        Results.Json(new PublicError(status, error.Code, error.Description, SafeTraceId.Resolve(context)),
            statusCode: status, contentType: "application/problem+json");
}
