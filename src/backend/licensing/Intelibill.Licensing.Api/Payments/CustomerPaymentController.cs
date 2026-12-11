using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Api.Mvc;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Payments;

/// <summary>
/// An order's payment, delegated by the merchant API: its state, the provider confirmations and their documents, the
/// start of an attempt and its verification. The verified delegation must name the account and bind each request's
/// action, method and path; a read carries no body, a write the exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/orders/{order:guid}/payment")]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerPaymentController(IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid order) =>
        ReadProof(account, CheckoutPaymentsV1.Read, CheckoutPaymentsV1.PaymentPath(account, order)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<CheckoutPaymentV1>>(

                new ReadCheckoutPaymentQuery(proof, account, order),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    /// <summary>The first page; a cursor in the query binds as it did, and the proof then refuses the query.</summary>
    [HttpGet("confirmations")]
    public Task<IResult> ConfirmationsAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromQuery] Guid? after = null) =>
        ListConfirmationsAsync(account, order, after);

    [HttpGet("confirmations/after/{after:guid}")]
    public Task<IResult> ConfirmationsAfterAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromRoute] Guid? after = null) =>
        ListConfirmationsAsync(account, order, after);

    [HttpGet("confirmations/{id:guid}/document")]
    public async Task<IResult> DocumentAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] Guid id)
    {
        var proof = ReadProof(
            account,
            CheckoutPaymentsV1.ConfirmationDocument,
            CheckoutPaymentsV1.ConfirmationDocumentPath(account, order, id));
        if (proof is null)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<PaymentConfirmationDocument>>(

            new ReadCheckoutPaymentConfirmationDocumentQuery(proof, account, order, id),
            HttpContext.RequestAborted);
        return result.IsError
            ? LicensingProblems.MerchantFailure(
                HttpContext,
                result.FirstError)
            : PaymentConfirmationAttachments.Attachment(HttpContext, result.Value, id);
    }

    [HttpPost("attempts")]
    public async Task<IResult> StartAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order)
    {
        var ct = HttpContext.RequestAborted;
        var proof = PostProof(account, CheckoutPaymentsV1.Start, CheckoutPaymentsV1.AttemptsPath(account, order));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<StartCheckoutPaymentV1>(

            Request,
            proof,
            CheckoutPaymentsV1.MaxStartBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<CheckoutPaymentStart>>(

            new StartCheckoutPaymentCommand(proof, account, order, request),
            ct);
        return result.IsError
            ? LicensingProblems.MerchantFailure(
                HttpContext,
                result.FirstError)
            : Results.Json(
                result.Value.Payment,
                statusCode: result.Value.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    [HttpPost("attempts/{attempt:guid}/verify")]
    public async Task<IResult> VerifyAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] Guid attempt)
    {
        var ct = HttpContext.RequestAborted;
        var proof = PostProof(account, CheckoutPaymentsV1.Verify, CheckoutPaymentsV1.VerifyPath(account, order, attempt));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<VerifyCheckoutPaymentV1>(

            Request,
            proof,
            CheckoutPaymentsV1.MaxVerifyBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<CheckoutPaymentV1>>(

            new VerifyCheckoutPaymentCommand(proof, account, order, attempt, request),
            ct));
    }

    // Local-only controls resolve the original simulator pin, independently of the current provider selection.
    [LocalOnly]
    [HttpPost("attempts/{attempt:guid}/simulator/capture")]
    public async Task<IResult> CaptureAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] Guid attempt)
    {
        var ct = HttpContext.RequestAborted;
        var proof = PostProof(account, CheckoutPaymentsV1.Simulate, CheckoutPaymentsV1.CapturePath(account, order, attempt));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<SimulateCheckoutCaptureV1>(

            Request,
            proof,
            CheckoutPaymentsV1.MaxVerifyBytes,
            ct) is not { } request)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        return MerchantDelegationRequest.Respond(
            HttpContext,
            await bus.InvokeAsync<ErrorOr<CheckoutPaymentV1>>(

            new SimulateCheckoutCaptureCommand(proof, account, order, attempt, request),
            ct));
    }

    private async Task<IResult> ListConfirmationsAsync(Guid account, Guid order, Guid? after) =>
        ReadProof(account, CheckoutPaymentsV1.Confirmations, CheckoutPaymentsV1.ConfirmationsPath(account, order, after)) is { } proof
            ? MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<PaymentConfirmationV1[]>>(

                new ListCheckoutPaymentConfirmationsQuery(proof, account, order, after),
                HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    private VerifiedBillingDelegation? ReadProof(Guid account, string action, string path) =>
        MerchantDelegationRequest.ReadGetProof(HttpContext, account, action, path);

    private VerifiedBillingDelegation? PostProof(Guid account, string action, string path) =>
        MerchantDelegationRequest.Bind(HttpContext, account, action, HttpMethods.Post, path);


}
