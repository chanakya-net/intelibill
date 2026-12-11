using ErrorOr;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>
/// Actor-scoped delegated routes: list the actor's billing accounts and create one explicitly. The verified delegation
/// names no account; a list binds a bodiless GET, a creation the exact bounded body its digest names.
/// </summary>
[Route(MerchantBillingDelegationV1.AccountsPath)]
[Authorize(Policy = CustomerBillingDelegation.DelegationPolicy)]
public sealed class CustomerBillingAccountController(IMessageBus bus) : ControllerBase
{
    [HttpGet]
    public Task<IResult> ListAsync([FromQuery] Guid? after) => ListPageAsync(after);

    [HttpGet("after/{after:guid}")]
    public Task<IResult> ListAfterAsync([FromRoute] Guid after) => ListPageAsync(after);

    [HttpPost]
    public async Task<IResult> CreateAsync()
    {
        var ct = HttpContext.RequestAborted;
        var proof = MerchantDelegationRequest.Bind(
            HttpContext,
            null,
            MerchantBillingDelegationV1.CreateAccount,
            HttpMethods.Post,
            MerchantBillingDelegationV1.AccountsPath);
        if (proof is null || await MerchantDelegationRequest.ReadBoundBodyAsync<CreateBillingAccountRequestV1>(
            Request,
            proof,
            MerchantBillingDelegationV1.MaximumCreateBodyBytes,
            ct) is not { } body)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<CreatedBillingAccount>>(new CreateBillingAccountCommand(proof, body), ct);
        if (result.IsError)
        {
            return LicensingProblems.MerchantFailure(HttpContext, result.FirstError);
        }

        return Results.Json(
            result.Value.Account,
            statusCode: result.Value.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }

    private async Task<IResult> ListPageAsync(Guid? after)
    {
        var proof = MerchantDelegationRequest.BindEmpty(
            HttpContext,
            null,
            MerchantBillingDelegationV1.ListAccounts,
            HttpMethods.Get,
            MerchantBillingDelegationV1.AccountListPath(after));
        if (proof is null)
        {
            return MerchantDelegationRequest.Invalid(HttpContext);
        }

        var result = await bus.InvokeAsync<ErrorOr<BillingAccountListV1>>(

            new ListBillingAccountsQuery(proof, after),
            HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.MerchantFailure(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }
}
