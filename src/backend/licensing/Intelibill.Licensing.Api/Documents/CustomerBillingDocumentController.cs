using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Documents;

/// <summary>
/// An order's accounting invoices, delegated by the merchant API: their versions, newest first and paged by version,
/// and the bytes of one version, checked against its recorded digest before they are answered.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/orders/{order:guid}/billing-documents")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerBillingDocumentController(IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ListAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order)
    {
        var proof = ReadProof(account, BillingDocumentsV1.List, BillingDocumentsV1.ListPath(account, order));
        if (proof is null)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<BillingDocumentListV1>>(

            new ListCustomerBillingDocumentsQuery(proof, account, order, null),
            HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpGet("before/{beforeVersion:int}")]
    public async Task<IResult> ListBeforeAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] int beforeVersion)
    {
        var proof = ReadProof(account, BillingDocumentsV1.List, BillingDocumentsV1.ListBeforePath(account, order, beforeVersion));
        if (proof is null)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<BillingDocumentListV1>>(

            new ListCustomerBillingDocumentsQuery(proof, account, order, beforeVersion),
            HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpGet("{version:guid}/content")]
    public async Task<IResult> ContentAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] Guid version)
    {
        var proof = ReadProof(account, BillingDocumentsV1.Download, BillingDocumentsV1.ContentPath(account, order, version));
        if (proof is null)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<BillingDocumentContent>>(

            new ReadCustomerBillingDocumentContentQuery(proof, account, order, version),
            HttpContext.RequestAborted);
        if (result.IsError)
        {
            return LicensingProblems.MerchantFailure(HttpContext, result.FirstError);
        }

        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers[BillingDocumentsV1.DigestHeader] = result.Value.Sha256;
        return Results.File(result.Value.Bytes, BillingDocumentsV1.MediaType, BillingDocumentsV1.FileName(version));
    }

    private VerifiedBillingDelegation? ReadProof(Guid account, string action, string path) =>
        MerchantDelegationRequest.ReadGetProof(HttpContext, account, action, path);

}
