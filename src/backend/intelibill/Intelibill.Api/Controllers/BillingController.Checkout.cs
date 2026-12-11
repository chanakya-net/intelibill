using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

public sealed partial class BillingController
{
    private const string OrdersRoute = "{accountId:guid}/orders";

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on service.
    [HttpPost("{accountId:guid}/lookups/orders")]
    [RequestSizeLimit(BillingLookupsV1.MaxRequestBytes)]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> LookupOrders(Guid accountId, BillingLookupRequestV1 request,
        [FromServices] IMerchantCheckoutOrders service, CancellationToken ct) =>
        ReadCaller() is { } caller ? CheckoutResponse(await service.LookupOrdersAsync(caller, accountId, request, ct)) : SessionInvalid();
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on service.
    [HttpPost(OrdersRoute)]
    [RateLimit(Limit = 30, PeriodInMinutes = 60, BackoffMinutes = 5, FailClosed = true)]
    [RequestSizeLimit(CheckoutOrdersV1.MaxCreateBytes)]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> CreateQuote(Guid accountId, CreateCheckoutQuoteV1 request,
        [FromServices] IMerchantCheckoutOrders service, CancellationToken ct)
    {
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await service.CreateQuoteAsync(caller, accountId, request, ct);
        return result.IsError ? Failure(result.FirstError) : StatusCode(
            result.Value.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK, result.Value.Quote);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on service.
    [HttpPost(OrdersRoute + "/{orderId:guid}/accept")]
    [RequestSizeLimit(CheckoutOrdersV1.MaxAcceptBytes)]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> AcceptQuote(Guid accountId, Guid orderId, AcceptCheckoutQuoteV1 request,
        [FromServices] IMerchantCheckoutOrders service, CancellationToken ct) =>
        ReadCaller() is { } caller ? CheckoutResponse(
            await service.AcceptQuoteAsync(caller, accountId, orderId, request, ct)) : SessionInvalid();
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on service.
    [HttpGet(OrdersRoute + "/{orderId:guid}")]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> ReadQuote(Guid accountId, Guid orderId,
        [FromServices] IMerchantCheckoutOrders service, CancellationToken ct) =>
        ReadCaller() is { } caller ? CheckoutResponse(await service.ReadQuoteAsync(caller, accountId, orderId, ct)) : SessionInvalid();
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on service.
    [HttpGet(OrdersRoute + "/operations/{kind}/{key:guid}")]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> RecoverQuote(Guid accountId, string kind, Guid key,
        [FromServices] IMerchantCheckoutOrders service, CancellationToken ct) =>
        ReadCaller() is { } caller ? CheckoutResponse(await service.RecoverQuoteAsync(caller, accountId, kind, key, ct)) : SessionInvalid();
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on service.
    [HttpGet(OrdersRoute + "/eligible-shops")]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> CheckoutCandidates(Guid accountId, [FromQuery] Guid? after,
        [FromServices] IMerchantCheckoutOrders service, CancellationToken ct) =>
        ReadCaller() is { } caller ? CheckoutResponse(
            await service.ReadCheckoutShopsAsync(caller, accountId, null, after, ct)) : SessionInvalid();
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on service.
    [HttpGet(OrdersRoute + "/{orderId:guid}/shops")]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> CheckoutShops(Guid accountId, Guid orderId, [FromQuery] Guid? after,
        [FromServices] IMerchantCheckoutOrders service, CancellationToken ct) =>
        ReadCaller() is { } caller ? CheckoutResponse(
            await service.ReadCheckoutShopsAsync(caller, accountId, orderId, after, ct)) : SessionInvalid();
#pragma warning restore CA1062

    private IActionResult CheckoutResponse<T>(ErrorOr<T> result) =>
        result.IsError ? Failure(result.FirstError) : Ok(result.Value);
}
