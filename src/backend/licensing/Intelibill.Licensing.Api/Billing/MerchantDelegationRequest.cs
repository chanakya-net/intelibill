using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Http.Features;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// The request adapter of the merchant-delegated entry points (the <c>MerchantBillingDelegation</c> scheme). The
/// scheme has already verified the assertion's signature; these checks bind that verified assertion to the request in
/// hand, before anything is dispatched. Provider-admin and service-signed entry points have their own.
/// </summary>
internal static class MerchantDelegationRequest
{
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

    /// <summary>
    /// The verified assertion when it names this account (or none, for an actor-scoped call) and binds this request's
    /// action, method and path. A write still reads its body through <see cref="ReadBoundBodyAsync{T}"/>.
    /// </summary>
    internal static VerifiedBillingDelegation? Bind(HttpContext context, Guid? account, string action, string method,
        string path) =>
        context.Features.Get<VerifiedBillingDelegation>() is { } proof && proof.AccountId == account
            && MatchesBinding(context.Request, proof, action, method, path)
            ? proof : null;

    /// <summary>
    /// <see cref="Bind"/> for a bodiless call: the assertion also names the digest of an empty body, and the request
    /// carries no body.
    /// </summary>
    internal static VerifiedBillingDelegation? BindEmpty(HttpContext context, Guid? account, string action,
        string method, string path) =>
        Bind(context, account, action, method, path) is { BodySha256: MerchantBillingDelegationV1.EmptyBodySha256 } proof
            && HasNoBody(context)
            ? proof : null;

    /// <summary>The verified assertion of a bodiless read: <see cref="BindEmpty"/> for GET.</summary>
    internal static VerifiedBillingDelegation? ReadGetProof(HttpContext context, Guid? account, string action, string path) =>
        BindEmpty(context, account, action, HttpMethods.Get, path);

    /// <summary><see cref="BindEmpty"/> for a GET, <see cref="Bind"/> for any other method, which reads its body next.</summary>
    internal static VerifiedBillingDelegation? ReadProof(HttpContext context, Guid? account, string action, string method,
        string path) =>
        method == HttpMethods.Get
            ? BindEmpty(context, account, action, method, path)
            : Bind(context, account, action, method, path);

    /// <summary>The request has no body and announces none.</summary>
    internal static bool HasNoBody(HttpContext context) =>
        context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true
        && context.Request.ContentLength is null or 0
        && !context.Request.Headers.ContainsKey("Transfer-Encoding");

    /// <summary>The answer to a request its verified assertion does not describe.</summary>
    internal static IResult Invalid(HttpContext context) =>
        CustomerBillingEndpoints.Problem(context, StatusCodes.Status401Unauthorized, BillingDelegationErrors.Invalid);

    /// <summary>A handler's answer: its value as JSON with <paramref name="status"/>, or its first error.</summary>
    internal static IResult Respond<T>(HttpContext context, ErrorOr<T> result, int status = StatusCodes.Status200OK) =>
        result.IsError
            ? CustomerBillingEndpoints.Failure(context, result.FirstError)
            : Results.Json(result.Value, statusCode: status);

    /// <summary>The bounded JSON body whose exact bytes the delegation's digest names, or null.</summary>
    internal static async Task<T?> ReadBoundBodyAsync<T>(HttpRequest request,
        VerifiedBillingDelegation delegation, int limit, CancellationToken cancellationToken) where T : class =>
        await SignedJsonBody.ReadAsync<T>(request, delegation.BodySha256, limit, cancellationToken);
}
