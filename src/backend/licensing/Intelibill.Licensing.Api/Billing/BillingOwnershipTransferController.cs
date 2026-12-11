using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using static Intelibill.Shared.Contracts.V1.BillingOwnershipTransfersV1;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Billing ownership transfers, delegated by the merchant API. The verified delegation must bind each request's
/// action, method and path, and name the account for an issue; a read carries no body, an issue or acceptance the
/// exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix)]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class BillingOwnershipTransferController(IMessageBus bus) : ControllerBase
{
    private const int IssueBodyBytes = 4096;
    private const int AcceptBodyBytes = 1024;

    [HttpPost("accounts/{accountId:guid}/ownership-transfers")]
    public async Task<IResult> IssueAsync([FromRoute] Guid accountId)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, accountId, Issue, HttpMethods.Post, IssuePath(accountId));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<IssueBillingOwnershipTransferV1>(

            Request,
            proof,
            IssueBodyBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new IssueBillingOwnershipTransferCommand(proof, accountId, request);
        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<BillingOwnershipAcknowledgementV1>>(
            command,
            ct),
            StatusCodes.Status202Accepted);
    }

    [HttpGet("ownership-transfers")]
    public Task<IResult> ReadInboxAsync([FromQuery] Guid? after) => ReadInboxPageAsync(after);

    [HttpGet("ownership-transfers/after/{after:guid}")]
    public Task<IResult> ReadInboxAfterAsync([FromRoute] Guid after) => ReadInboxPageAsync(after);

    [HttpGet("ownership-transfers/{transfer:guid}")]
    public async Task<IResult> PreviewAsync([FromRoute] Guid transfer) =>
        MerchantDelegationRequest.BindEmpty(HttpContext, null, Preview, HttpMethods.Get, PreviewPath(transfer)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingOwnershipProposalV1>>(

                new PreviewBillingOwnershipTransferQuery(proof, transfer),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    [HttpPost("ownership-transfers/{transfer:guid}/accept")]
    public async Task<IResult> AcceptAsync([FromRoute] Guid transfer)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, null, Accept, HttpMethods.Post, AcceptPath(transfer));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<AcceptBillingOwnershipTransferV1>(

            Request,
            proof,
            AcceptBodyBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new AcceptBillingOwnershipTransferCommand(proof, transfer, request);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<BillingOwnershipOutcomeV1>>(command, ct));
    }

    [HttpGet("ownership-transfer-operations/{operation}/{key:guid}")]
    public async Task<IResult> RecoverAsync(
        [FromRoute] string operation,
        [FromRoute] Guid key)
    {
        var ct = HttpContext.RequestAborted;
        if (!IsOperation(operation)
            || MerchantDelegationRequest.BindEmpty(
                HttpContext,
                null,
                Recover,
                HttpMethods.Get,
                OperationPath(operation, key))
                is not { } proof)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        return operation == "issue"
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingOwnershipAcknowledgementV1>>(

                new RecoverBillingOwnershipIssueQuery(proof, key),
                ct))
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingOwnershipOutcomeV1>>(

                new RecoverBillingOwnershipAcceptanceQuery(proof, key),
                ct));
    }

    private async Task<IResult> ReadInboxPageAsync(Guid? after) =>
        MerchantDelegationRequest.BindEmpty(HttpContext, null, Inbox, HttpMethods.Get, InboxPath(after)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingOwnershipInboxV1>>(

                new ReadBillingOwnershipInboxQuery(proof, after),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

}
