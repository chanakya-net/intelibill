using System.Net.Http.Headers;
using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Trials;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Trials;

/// <summary>
/// The merchant's signed delivery of a shop trial consent. It is service-signed, not delegated, so it carries no
/// authorization metadata: the bearer is verified here as a trial delivery assertion, which must name the exact path
/// and the digest of the exact bounded body before the consent is read and dispatched.
/// </summary>
[Route(ShopTrialsV1.DeliveryPath)]
public sealed class ShopTrialDeliveryController(ITrialDeliveryVerifier verifier, IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> ReceiveAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (VerifyBearer() is not { } proof
            || await SignedJsonBody.ReadAsync<ShopTrialConsentV1>(
                Request,
                proof.Digest,
                ShopTrialsV1.MaximumBodyBytes,
                ct)
                is not { } consent
            || !Valid(consent))
        {
            return LicensingProblems.MerchantProblem(HttpContext, StatusCodes.Status401Unauthorized, Errors.Billing.DelegationInvalid);
        }

        var result = await bus.InvokeAsync<ErrorOr<ShopTrialDeliveryResultV1>>(new ApplyShopTrialConsentCommand(consent, proof), ct);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    private TrialDeliveryProof? VerifyBearer()
    {
        var authorization = Request.Headers.Authorization;
        var rawTarget = HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (Request.Path != ShopTrialsV1.DeliveryPath || Request.PathBase.HasValue || Request.QueryString.HasValue
            || (!string.IsNullOrEmpty(rawTarget) && rawTarget != ShopTrialsV1.DeliveryPath)
            || authorization.Count != 1 || !AuthenticationHeaderValue.TryParse(
                authorization[0],
                out var credential)
            || !credential.Scheme.Equals(
                "Bearer",
                StringComparison.OrdinalIgnoreCase)
            || credential.Parameter is not { } token)
        {
            return null;
        }

        return verifier.VerifyTrialDelivery(token);
    }

    private static bool Valid(ShopTrialConsentV1 consent) =>
        consent.EventId != Guid.Empty && consent.ShopId != Guid.Empty && consent.ActorId != Guid.Empty
        && consent.MembershipId != Guid.Empty && consent.AuthorityVersion >= 0 && consent.ActiveMembers > 0
        && consent.AcceptedAt.Offset == TimeSpan.Zero && consent.AcceptedAt > DateTimeOffset.UnixEpoch
        && consent.AcceptedAt < DateTimeOffset.MaxValue.AddDays(-ShopTrialsV1.DurationDays)
        && consent.AcceptedAt.UtcTicks % 10 == 0 && ShopTrialsV1.Valid(consent.Acceptance);
}
