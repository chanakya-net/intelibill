using System.Net.Http.Headers;
using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// The merchant's signed delivery of a shop owner's affiliation decision. It is service-signed, not delegated, so it
/// carries no authorization metadata: the bearer is verified here as an affiliation delivery assertion, which must name
/// the exact path and the digest of the exact bounded body before the decision is read and dispatched.
/// </summary>
[Route(ShopAffiliationsV1.DeliveryPath)]
public sealed class ShopAffiliationDeliveryController(IShopAffiliationDeliveryVerifier verifier, IMessageBus bus) : ControllerBase
{
    [HttpPost]
    public async Task<IResult> ReceiveAsync()
    {
        var ct = HttpContext.RequestAborted;
        if (VerifyBearer() is not { } proof
            || await SignedJsonBody.ReadAsync<ShopAffiliationDecisionV1>(
                Request,
                proof.Digest,
                ShopAffiliationDeliveryV1.MaximumBodyBytes,
                ct) is not { } decision
            || !IsValid(decision))
        {
            return LicensingProblems.MerchantProblem(HttpContext, StatusCodes.Status401Unauthorized, Errors.Billing.DelegationInvalid);
        }

        var result = await bus.InvokeAsync<ErrorOr<ShopAffiliationAcknowledgementV1>>(

            new ApplyShopAffiliationDecisionCommand(decision, proof),
            ct);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    private VerifiedAffiliationDelivery? VerifyBearer()
    {
        var authorization = Request.Headers.Authorization;
        var rawTarget = HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (Request.Path != ShopAffiliationsV1.DeliveryPath || Request.PathBase.HasValue || Request.QueryString.HasValue
            || (!string.IsNullOrEmpty(rawTarget) && rawTarget != ShopAffiliationsV1.DeliveryPath)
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

        return verifier.VerifyDelivery(token);
    }

    private static bool IsValid(ShopAffiliationDecisionV1 item) =>
        item.EventId != Guid.Empty && item.RequestId != Guid.Empty && item.AccountId != Guid.Empty
        && item.ShopId != Guid.Empty && item.TermId != Guid.Empty && item.ActorId != Guid.Empty
        && item.MembershipId != Guid.Empty && item.AuthorityVersion >= 0
        && item.ShopName is { Length: > 0 and <= 250 } && item.OwnerName is { Length: > 0 and <= 300 }
        && item.AcceptedAt != default && item.AcceptedAt.Offset == TimeSpan.Zero;
}
