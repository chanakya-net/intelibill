using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Subscriptions;

/// <summary>
/// A term's scheduled cancellation and its withdrawal, delegated by the merchant API. The verified delegation must name
/// the account and bind each request's action, method and path; a write reads the exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath + "/{account:guid}/subscriptions/{term:guid}/cancellation")]
[Authorize(Policy = CustomerBillingEndpoints.DelegationPolicy)]
public sealed class CustomerSubscriptionCancellationController(
    ScheduleCancellationHandler cancellations,
    WithdrawCancellationHandler withdrawals) : ControllerBase
{
    /// <summary>The first page. Its endpoint passed no cursor, so none binds from the query; the proof refuses one.</summary>
    [HttpGet]
    public Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid term) =>
        ReadPageAsync(account, term, null);

    [HttpGet("after/{after:guid}")]
    public Task<IResult> ReadAfterAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromRoute] Guid? after) =>
        ReadPageAsync(account, term, after);

    [HttpPost]
    public async Task<IResult> ScheduleAsync([FromRoute] Guid account, [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, account, SubscriptionCancellationsV1.Schedule, HttpMethods.Post,
            SubscriptionCancellationsV1.Path(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<ScheduleSubscriptionCancellationV1>(
                Request, proof, SubscriptionCancellationsV1.MaximumBodyBytes, ct) is not { } request)
            return MerchantDelegationRequest.Invalid(HttpContext);

        return Answer(await cancellations.ScheduleAsync(proof, account, term, request, ct));
    }

    [HttpGet("operations/{operation:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromRoute] Guid operation)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(HttpContext, account, SubscriptionCancellationsV1.Recover,
            SubscriptionCancellationsV1.OperationPath(account, term, operation));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : Answer(await cancellations.RecoverAsync(proof, account, term, operation, HttpContext.RequestAborted));
    }

    [HttpPost("withdrawal")]
    public async Task<IResult> WithdrawAsync([FromRoute] Guid account, [FromRoute] Guid term)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, account, SubscriptionCancellationsV1.Withdraw, HttpMethods.Post,
            SubscriptionCancellationsV1.WithdrawalPath(account, term));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<WithdrawSubscriptionCancellationV1>(
                Request, proof, SubscriptionCancellationsV1.MaximumBodyBytes, ct) is not { } request)
            return MerchantDelegationRequest.Invalid(HttpContext);

        return Answer(await withdrawals.WithdrawAsync(proof, account, term, request, ct));
    }

    [HttpGet("withdrawal/operations/{operation:guid}")]
    public async Task<IResult> RecoverWithdrawalAsync([FromRoute] Guid account, [FromRoute] Guid term, [FromRoute] Guid operation)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(HttpContext, account, SubscriptionCancellationsV1.WithdrawRecover,
            SubscriptionCancellationsV1.WithdrawalOperationPath(account, term, operation));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : Answer(await withdrawals.RecoverAsync(proof, account, term, operation, HttpContext.RequestAborted));
    }

    private async Task<IResult> ReadPageAsync(Guid account, Guid term, Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(HttpContext, account, SubscriptionCancellationsV1.Read,
            SubscriptionCancellationsV1.DetailPath(account, term, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : Answer(await cancellations.ReadAsync(proof, account, term, after, HttpContext.RequestAborted));
    }

    private IResult Answer<T>(ErrorOr<T> result) =>
        result.IsError ? CustomerBillingEndpoints.Failure(HttpContext, result.FirstError) : Results.Json(result.Value);
}
