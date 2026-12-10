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
    /// The verified assertion of a bodiless read: it names this account (or none, for an actor-scoped read), this
    /// action, GET and this path, and the digest of an empty body, and the request carries no body.
    /// </summary>
    internal static VerifiedBillingDelegation? ReadProof(HttpContext context, Guid? account, string action, string path)
    {
        var proof = context.Features.Get<VerifiedBillingDelegation>();
        var request = context.Request;
        return proof is not null && proof.AccountId == account
            && MatchesBinding(request, proof, action, HttpMethods.Get, path)
            && proof.BodySha256 == MerchantBillingDelegationV1.EmptyBodySha256
            && context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true
            && request.ContentLength is null or 0 && !request.Headers.ContainsKey("Transfer-Encoding")
            ? proof : null;
    }

    /// <summary>The bounded JSON body whose exact bytes the delegation's digest names, or null.</summary>
    internal static async Task<T?> ReadBoundBodyAsync<T>(HttpRequest request,
        VerifiedBillingDelegation delegation, int limit, CancellationToken cancellationToken) where T : class =>
        await SignedJsonBody.ReadAsync<T>(request, delegation.BodySha256, limit, cancellationToken);
}
