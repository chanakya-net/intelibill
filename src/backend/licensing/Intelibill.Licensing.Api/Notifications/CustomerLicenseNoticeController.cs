using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Billing;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Notifications;

/// <summary>
/// Licence notices and billing notice contacts, delegated by the merchant API. The verified delegation proof must bind
/// each request's action, method and path (and name the account where one is in the path); a write must also carry
/// the exact bounded body the proof's digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.InternalPrefix)]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerLicenseNoticeController(IMessageBus bus) : ControllerBase
{
    private const int MaxRequestBytes = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpGet("shops/{shop:guid}/notices")]
    public Task<IResult> ReadShopAsync([FromRoute] Guid shop) => ReadShopAsync(shop, null);

    [HttpGet("shops/{shop:guid}/notices/after/{after:guid}")]
    public Task<IResult> ReadShopAfterAsync([FromRoute] Guid shop, [FromRoute] Guid after) => ReadShopAsync(shop, after);

    [HttpGet("accounts/{account:guid}/notices")]
    public Task<IResult> ReadAccountAsync([FromRoute] Guid account) => ReadAccountAsync(account, null);

    [HttpGet("accounts/{account:guid}/notices/after/{after:guid}")]
    public Task<IResult> ReadAccountAfterAsync([FromRoute] Guid account, [FromRoute] Guid after) =>
        ReadAccountAsync(account, after);

    [HttpGet("accounts/{account:guid}/notice-contacts")]
    public Task<IResult> ListContactsAsync([FromRoute] Guid account) => ListContactsAsync(account, null);

    [HttpGet("accounts/{account:guid}/notice-contacts/after/{after:guid}")]
    public Task<IResult> ListContactsAfterAsync([FromRoute] Guid account, [FromRoute] Guid after) =>
        ListContactsAsync(account, after);

    [HttpPost("accounts/{account:guid}/notice-contacts")]
    public async Task<IResult> ApproveContactAsync([FromRoute] Guid account)
    {
        var ct = HttpContext.RequestAborted;
        var body = await ReadVerifiedPostAsync<ApproveBillingContactRequestV1>(

            account,
            LicenseNoticesV1.ContactApprove,
            LicenseNoticesV1.AccountContactsPath(account),
            ct);
        if (body is not { } verified)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ApproveBillingContactCommand(verified.Proof, account, verified.Payload);
        var result = await bus.InvokeAsync<ErrorOr<BillingContactV1>>(command, ct);
        return result.IsError
            ? LicensingProblems.MerchantFailure(
                HttpContext,
                result.FirstError)
            : Results.Json(result.Value, statusCode: StatusCodes.Status201Created);
    }

    [HttpPost("accounts/{account:guid}/notice-contacts/{contactId:guid}/revoke")]
    public async Task<IResult> RevokeContactByOwnerAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid contactId)
    {
        var ct = HttpContext.RequestAborted;
        var body = await ReadVerifiedPostAsync<RevokeBillingContactRequestV1>(

            account,
            LicenseNoticesV1.ContactOwnerRevoke,
            LicenseNoticesV1.ContactOwnerRevokePath(account, contactId),
            ct);
        if (body is not { } verified)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RevokeBillingContactByOwnerCommand(verified.Proof, account, contactId, verified.Payload);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<BillingContactV1>>(command, ct));
    }

    [HttpPost("notice-contacts/{contactId:guid}/consent")]
    public async Task<IResult> ConfirmSelfConsentAsync([FromRoute] Guid contactId)
    {
        var ct = HttpContext.RequestAborted;
        var body = await ReadVerifiedPostAsync<ConfirmBillingContactConsentRequestV1>(

            null,
            LicenseNoticesV1.ContactSelfConsent,
            LicenseNoticesV1.ContactSelfConsentPath(contactId),
            ct);
        if (body is not { } verified)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new ConfirmBillingContactSelfConsentCommand(verified.Proof, contactId, verified.Payload);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<BillingContactV1>>(command, ct));
    }

    [HttpPost("notice-contacts/{contactId:guid}/revoke")]
    public async Task<IResult> RevokeContactByHolderAsync([FromRoute] Guid contactId)
    {
        var ct = HttpContext.RequestAborted;
        var body = await ReadVerifiedPostAsync<RevokeBillingContactRequestV1>(

            null,
            LicenseNoticesV1.ContactSelfRevoke,
            LicenseNoticesV1.ContactSelfRevokePath(contactId),
            ct);
        if (body is not { } verified)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var command = new RevokeBillingContactByHolderCommand(verified.Proof, contactId, verified.Payload);
        return MerchantDelegationRequest.Respond(HttpContext, await bus.InvokeAsync<ErrorOr<BillingContactV1>>(command, ct));
    }

    private async Task<IResult> ReadShopAsync(
        Guid shop,
        Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(

            HttpContext,
            null,
            LicenseNoticesV1.ShopRead,
            LicenseNoticesV1.ShopNoticesPath(shop, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<ShopLicenseNoticesV1>>(

                new ReadShopLicenseNoticesQuery(proof, shop, after),
                HttpContext.RequestAborted));
    }

    private async Task<IResult> ReadAccountAsync(
        Guid account,
        Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(

            HttpContext,
            account,
            LicenseNoticesV1.AccountRead,
            LicenseNoticesV1.AccountNoticesPath(account, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<AccountLicenseNoticesV1>>(

                new ReadAccountLicenseNoticesQuery(proof, account, after),
                HttpContext.RequestAborted));
    }

    private async Task<IResult> ListContactsAsync(
        Guid account,
        Guid? after)
    {
        var proof = MerchantDelegationRequest.ReadGetProof(

            HttpContext,
            account,
            LicenseNoticesV1.ContactList,
            LicenseNoticesV1.AccountContactsPath(account, after));
        return proof is null
            ? MerchantDelegationRequest.Invalid(HttpContext)
            : MerchantDelegationRequest.Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingContactsPageV1>>(

                new ListBillingContactsQuery(proof, account, after),
                HttpContext.RequestAborted));
    }

    private async Task<(VerifiedBillingDelegation Proof, T Payload)?> ReadVerifiedPostAsync<T>(
        Guid? account,
        string action,
        string path,
        CancellationToken ct) where T : class
    {
        var proof = HttpContext.Features.Get<VerifiedBillingDelegation>();
        if (proof is null
            || proof.AccountId != account
            || !MerchantDelegationRequest.MatchesBinding(Request, proof, action, HttpMethods.Post, path))
        {
            return null;
        }

        var buffer = new byte[MaxRequestBytes + 1];
        var read = await Request.Body.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        if (read == 0 || read > MaxRequestBytes)
        {
            return null;
        }

        var bytes = buffer.AsSpan(0, read).ToArray();
        if (!string.Equals(SignedServiceAssertion.Digest(bytes), proof.BodySha256, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<T>(bytes, Json);
            return payload is null ? null : (proof, payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }


}
