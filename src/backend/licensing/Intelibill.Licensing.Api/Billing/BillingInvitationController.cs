using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static Intelibill.Shared.Contracts.V1.BillingInvitationsV1;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Billing invitations and the account roster, delegated by the merchant API. The verified delegation must bind each
/// request's action, method and path, and name the account where one is in the path; a read and the invitation proof
/// carry no body, an issue or acceptance the exact bounded body the digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix)]
[Authorize(Policy = CustomerBillingEndpoints.DelegationPolicy)]
public sealed class BillingInvitationController(BillingInvitationHandlers handler) : ControllerBase
{
    [HttpGet("accounts/{accountId:guid}/invitations/owner")]
    public async Task<IResult> ReadOwnerAsync([FromRoute] Guid accountId) =>
        MerchantDelegationRequest.BindEmpty(HttpContext, accountId, OwnerCheck, HttpMethods.Get,
            AccountInvitations(accountId) + "/owner") is { } proof
            ? Respond(await handler.OwnerAsync(proof, HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    [HttpPost("accounts/{accountId:guid}/invitations")]
    public async Task<IResult> IssueAsync([FromRoute] Guid accountId)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, accountId, Issue, HttpMethods.Post, AccountInvitations(accountId));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<IssueBillingInvitationV1>(
                Request, proof, MaximumRequestBytes, ct) is not { } body)
            return MerchantDelegationRequest.Invalid(HttpContext);

        return Respond(await handler.IssueAsync(proof, body, ct), StatusCodes.Status202Accepted);
    }

    [HttpGet("accounts/{accountId:guid}/members")]
    public Task<IResult> ReadRosterAsync([FromRoute] Guid accountId, [FromQuery] Guid? after) =>
        ReadRosterPageAsync(accountId, after);

    [HttpGet("accounts/{accountId:guid}/members/after/{after:guid}")]
    public Task<IResult> ReadRosterAfterAsync([FromRoute] Guid accountId, [FromRoute] Guid after) =>
        ReadRosterPageAsync(accountId, after);

    [HttpGet("invitations")]
    public Task<IResult> ReadInboxAsync([FromQuery] Guid? after) => ReadInboxPageAsync(after);

    [HttpGet("invitations/after/{after:guid}")]
    public Task<IResult> ReadInboxAfterAsync([FromRoute] Guid after) => ReadInboxPageAsync(after);

    [HttpPost("invitations/{invitationId:guid}/proof")]
    public async Task<IResult> IssueProofAsync([FromRoute] Guid invitationId) =>
        MerchantDelegationRequest.BindEmpty(HttpContext, null, Proof, HttpMethods.Post, Invitation(invitationId, "proof"))
            is { } proof
            ? Respond(await handler.ProofAsync(proof, invitationId, HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    [HttpPost("invitations/{invitationId:guid}/accept")]
    public async Task<IResult> AcceptAsync([FromRoute] Guid invitationId)
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(HttpContext, null, Accept, HttpMethods.Post, Invitation(invitationId, "accept"));
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<AcceptBillingInvitationV1>(
                Request, proof, MaximumRequestBytes, ct) is not { } body)
            return MerchantDelegationRequest.Invalid(HttpContext);

        return Respond(await handler.AcceptAsync(proof, invitationId, body, ct));
    }

    private async Task<IResult> ReadRosterPageAsync(Guid accountId, Guid? after) =>
        MerchantDelegationRequest.BindEmpty(HttpContext, accountId, Roster, HttpMethods.Get, Members(accountId, after))
            is { } proof
            ? Respond(await handler.RosterAsync(proof, after, HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    private async Task<IResult> ReadInboxPageAsync(Guid? after) =>
        MerchantDelegationRequest.BindEmpty(HttpContext, null, Inbox, HttpMethods.Get, InboxPage(after)) is { } proof
            ? Respond(await handler.InboxAsync(proof, after, HttpContext.RequestAborted))
            : MerchantDelegationRequest.Invalid(HttpContext);

    private IResult Respond<T>(ErrorOr<T> result, int status = StatusCodes.Status200OK) =>
        result.IsError
            ? CustomerBillingEndpoints.Failure(HttpContext, result.FirstError)
            : Results.Json(result.Value, statusCode: status);
}
