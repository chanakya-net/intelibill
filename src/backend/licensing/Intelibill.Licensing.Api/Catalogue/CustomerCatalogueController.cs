using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Catalogue;

/// <summary>
/// The published catalogue and the change stamps, delegated by the merchant API. Each is a bodiless GET whose verified
/// delegation binds its action and path; only an account's change stamps name an account.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix)]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCatalogueController(IMessageBus bus) : ControllerBase
{
    [HttpGet("change-stamps")]
    public Task<IResult> ReadStampsAsync([FromQuery] Guid? account) => ReadChangeStampsAsync(account);

    [HttpGet("change-stamps/{account:guid}")]
    public Task<IResult> ReadAccountStampsAsync([FromRoute] Guid account) => ReadChangeStampsAsync(account);

    [HttpGet("plans")]
    public Task<IResult> ReadPlansAsync([FromQuery] Guid? after) => ReadPlanPageAsync(after);

    [HttpGet("plans/after/{after:guid}")]
    public Task<IResult> ReadPlansAfterAsync([FromRoute] Guid after) => ReadPlanPageAsync(after);

    [HttpGet("plans/versions/{versionId:guid}")]
    public async Task<IResult> ReadVersionAsync([FromRoute] Guid versionId)
    {
        var proof = ReadCatalogueProof(PublishedCatalogueV1.VersionPath(versionId));
        if (proof is null || versionId == Guid.Empty)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<PublishedPlanVersionV1>>(

            new ReadPublishedPlanVersionQuery(proof, versionId),
            HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    // The stamp reader checks the empty-body digest itself, with the rest of the assertion it observes under.
    private async Task<IResult> ReadChangeStampsAsync(Guid? account)
    {
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            BillingChangeStampsV1.Action(account),
            HttpMethods.Get,
            BillingChangeStampsV1.Path(account));
        if (proof is null || !MerchantDelegationRequest.HasNoBody(HttpContext))
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        Response.Headers.CacheControl = "no-store";
        var result = await bus.InvokeAsync<ErrorOr<BillingChangeStampsV1>>(

            new ReadBillingChangeStampsQuery(proof),
            HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    private async Task<IResult> ReadPlanPageAsync(Guid? after)
    {
        var proof = ReadCatalogueProof(PublishedCatalogueV1.ReadPath(after));
        if (proof is null || after == Guid.Empty)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<PublishedCatalogueV1>>(

            new ReadPublishedCatalogueQuery(proof, after),
            HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    private VerifiedBillingDelegation? ReadCatalogueProof(string path) =>
        MerchantDelegationRequest.BindEmpty(HttpContext, null, PublishedCatalogueV1.Read, HttpMethods.Get, path);
}
