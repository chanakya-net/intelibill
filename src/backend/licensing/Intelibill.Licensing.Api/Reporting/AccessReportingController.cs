using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Reporting;

/// <summary>
/// Provider access reporting through a real provider session only. The live grant is re-read under lock inside each
/// response's transaction and decides which sections exist; responses are no-store and never mutate anything.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.StatusPolicy)]
public sealed class AccessReportingController(
    ReadAccessOverviewQueryHandler overview,
    ReadAccountTimelineQueryHandler timeline,
    ReadMoneyReportQueryHandler money,
    ReadFinanceAttentionQueryHandler financeAttention,
    ReadAccessAttentionQueryHandler accessAttention) : ControllerBase
{
    [HttpGet("accounts/{account:guid}/access-overview")]
    public async Task<IResult> ReadOverviewAsync(
        [FromRoute] Guid account,
        [FromQuery] Guid? shop,
        [FromQuery] int? limit,
        [FromQuery] string? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        return Respond(await overview.ReadAsync(caller, account, shop, limit ?? ReportingPartitions.DefaultPageSize, after,
            HttpContext.RequestAborted));
    }

    [HttpGet("accounts/{account:guid}/timeline")]
    public async Task<IResult> ReadTimelineAsync(
        [FromRoute] Guid account,
        [FromQuery] Guid? shop,
        [FromQuery] int? limit,
        [FromQuery] string? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        return Respond(await timeline.ReadAsync(caller, account, shop, limit ?? ReportingPartitions.DefaultPageSize, after,
            HttpContext.RequestAborted));
    }

    /// <summary>Every filter arrives as text so a malformed value is judged only after the live Finance grant.</summary>
    [HttpGet("reports/money")]
    public async Task<IResult> ReadMoneyAsync(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] string? currency,
        [FromQuery] string? accountId,
        [FromQuery] string? limit,
        [FromQuery] string? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        return Respond(await money.ReadAsync(caller, new(from, to, currency, accountId, limit, after),
            HttpContext.RequestAborted));
    }

    /// <summary>Every filter arrives as text so malformed inputs are judged only after the live Billing grant.</summary>
    [HttpGet("attention/finance")]
    public async Task<IResult> ReadFinanceAttentionAsync(
        [FromQuery] string? accountId,
        [FromQuery] string? kind,
        [FromQuery] string? limit,
        [FromQuery] string? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        return Respond(await financeAttention.ReadAsync(caller, new(accountId, kind, limit, after), HttpContext.RequestAborted));
    }

    /// <summary>Every filter arrives as text so malformed inputs are judged only after live provider authority.</summary>
    [HttpGet("attention/access")]
    public async Task<IResult> ReadAccessAttentionAsync(
        [FromQuery] string? accountId,
        [FromQuery] string? kind,
        [FromQuery] string? itemId,
        [FromQuery] string? endingWithinMinutes,
        [FromQuery] string? ackAgeMinutes,
        [FromQuery] string? limit,
        [FromQuery] string? after)
    {
        Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var request = new AccessAttentionRequest(accountId, kind, itemId, endingWithinMinutes, ackAgeMinutes, limit, after);
        return Respond(await accessAttention.ReadAsync(caller, request, HttpContext.RequestAborted));
    }

    private IResult Respond<T>(ErrorOr<T> result) =>
        result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError) : Results.Json(result.Value);
}
