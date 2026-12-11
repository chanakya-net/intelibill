using ErrorOr;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Coverage transfers between billing accounts and their consents, delegated by the merchant API. Every route is bound
/// to one signed action, method, path and body; preview and create are distinct actions, and each consent route names
/// exactly one account, transfer, purpose and decision. A purpose or decision the contract does not name is not found,
/// before the delegation is read.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerCoverageTransferController(IMessageBus bus) : ControllerBase
{
    private const string Requests = "subscriptions/{term:guid}/coverage-transfers";
    private const string Transfer = "coverage-transfers/{transfer:guid}";

    [HttpPost(Requests + "/preview")]
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CoverageTransfersV1.Preview,
            HttpMethods.Post,
            CoverageTransfersV1.PreviewPath(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<PreviewCoverageTransferV1>(

            Request,
            proof,
            CoverageTransfersV1.MaxRequestBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var query = new PreviewCustomerCoverageTransferQuery(proof, account, term, body);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<CoverageTransferPreviewV1>>(query, ct));
    }

    [HttpPost(Requests)]
    public async Task<IResult> RequestAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CoverageTransfersV1.Request,
            HttpMethods.Post,
            CoverageTransfersV1.RequestPath(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<RequestCoverageTransferV1>(

            Request,
            proof,
            CoverageTransfersV1.MaxRequestBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RequestCoverageTransferCommand(proof, account, term, body);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<CoverageTransferV1>>(command, ct));
    }

    [HttpGet(Requests + "/operations/{key:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid term,
        [FromRoute] Guid key)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageTransfersV1.Recover,
            HttpMethods.Get,
            CoverageTransfersV1.RecoverPath(account, term, key));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageTransferV1>>(

                new RecoverCoverageTransferRequestQuery(proof, account, term, key),
                HttpContext.RequestAborted));
    }

    [HttpGet("coverage-transfers")]
    public async Task<IResult> ListAsync([FromRoute] Guid account)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageTransfersV1.List,
            HttpMethods.Get,
            CoverageTransfersV1.ListPath(account));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageTransferListV1>>(

                new ListCustomerCoverageTransfersQuery(proof, account),
                HttpContext.RequestAborted));
    }

    [HttpGet(Transfer)]
    public async Task<IResult> ReadAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid transfer)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageTransfersV1.Read,
            HttpMethods.Get,
            CoverageTransfersV1.ReadPath(account, transfer));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageTransferV1>>(

                new ReadCoverageTransferQuery(proof, account, transfer),
                HttpContext.RequestAborted));
    }

    [HttpPost(Transfer + "/consents/{purpose}/{decision}")]
    public async Task<IResult> DecideAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid transfer,
        [FromRoute] string purpose,
        [FromRoute] string decision)
    {
        var ct = HttpContext.RequestAborted;
        if (CoverageTransfersV1.BillingPurpose(purpose) is not { } bound || CoverageTransfersV1.Decision(decision) is not { } kind)
        {
            return Results.NotFound();
        }

        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            account,
            CoverageTransfersV1.Consent,
            HttpMethods.Post,
            CoverageTransfersV1.ConsentPath(account, transfer, bound, kind));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<CoverageTransferDecisionV1>(

            Request,
            proof,
            CoverageTransfersV1.MaxRequestBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new DecideCoverageTransferConsentCommand(proof, account, transfer, bound, kind, body);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<CoverageTransferV1>>(command, ct));
    }

    [HttpGet(Transfer + "/consents/{purpose}/operations/{key:guid}")]
    public async Task<IResult> RecoverDecisionAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid transfer,
        [FromRoute] string purpose,
        [FromRoute] Guid key)
    {
        if (CoverageTransfersV1.BillingPurpose(purpose) is not { } bound)
        {
            return Results.NotFound();
        }

        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            account,
            CoverageTransfersV1.ConsentRecover,
            HttpMethods.Get,
            CoverageTransfersV1.ConsentRecoverPath(account, transfer, bound, key));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageTransferV1>>(

                new RecoverCoverageTransferConsentQuery(proof, account, transfer, bound, key),
                HttpContext.RequestAborted));
    }

    [HttpGet("coverage-transfer-shops/{shop:guid}/{transfer:guid}/owner")]
    public async Task<IResult> ReadForOwnerAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid shop,
        [FromRoute] Guid transfer)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            null,
            CoverageTransfersV1.OwnerRead,
            HttpMethods.Get,
            CoverageTransfersV1.OwnerPath(account, shop, transfer));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CoverageTransferOwnerTermsV1>>(

                new ReadCoverageTransferForOwnerQuery(proof, account, shop, transfer),
                HttpContext.RequestAborted));
    }
}
