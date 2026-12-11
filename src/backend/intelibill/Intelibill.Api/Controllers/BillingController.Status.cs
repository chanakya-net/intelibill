using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Billing;
using Intelibill.Shared.Web.PublicErrors;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

/// <summary>
/// Licensing subscription status. The shop read is for any live member of the active shop; the account read is
/// for billing members, with or without any shop. Neither result gates a merchant action.
/// </summary>
public sealed partial class BillingController
{
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on status.
    [HttpGet("/api/licensing/shops/{shopId:guid}/status")]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> ShopStatus(Guid shopId, [FromServices] IMerchantSubscriptionStatus status,
        CancellationToken ct)
    {
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await status.ReadShopAsync(caller, shopId, ct);
        return result.IsError ? Failure(result.FirstError) : Ok(result.Value);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on reader.
    [HttpGet("/api/licensing/shops/{shopId:guid}/trading-authority")]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> TradingAuthority(Guid shopId, [FromServices] IShopTradingAuthorityReader reader,
        CancellationToken ct)
    {
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await reader.ReadAsync(caller.Session, shopId, ct);
        if (!result.IsError)
        {
            return Ok(result.Value);
        }

        var failure = Failure(result.FirstError);
        if (result.FirstError.Metadata?.GetValueOrDefault("enforced") is bool enforced &&
            failure.Value is PublicError problem)
        {
            var details = new ProblemDetails
            {
                Status = problem.Status,
                Title = problem.Title,
                Type = problem.Type,
                Extensions = { ["code"] = problem.Code, ["traceId"] = problem.TraceId, ["enforced"] = enforced },
            };
            failure.Value = details;
        }

        return failure;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on status.
    [HttpGet("{accountId:guid}/subscriptions")]
    [LicenceAction(LicenceAction.Billing)]
    public async Task<IActionResult> AccountSubscriptions(Guid accountId, [FromQuery] Guid? after,
        [FromServices] IMerchantSubscriptionStatus status, CancellationToken ct)
    {
        if (ReadCaller() is not { } caller)
        {
            return SessionInvalid();
        }

        var result = await status.ReadAccountAsync(caller, accountId, after, ct);
        return result.IsError ? Failure(result.FirstError) : Ok(result.Value);
    }
#pragma warning restore CA1062
}
