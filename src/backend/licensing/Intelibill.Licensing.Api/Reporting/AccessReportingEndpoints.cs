using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Catalogue;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Reporting;

namespace Intelibill.Licensing.Api.Reporting;

/// <summary>
/// Provider access reporting through a real provider session only. The live grant is re-read under lock inside each
/// response's transaction and decides which sections exist; responses are no-store and never mutate anything.
/// </summary>
internal static class AccessReportingEndpoints
{
    internal static void MapAccessReporting(this WebApplication app)
    {
        app.MapProviderLookups();
        var group = app.MapGroup("/api/admin/accounts/{account:guid}").RequireAuthorization(ProviderSessions.StatusPolicy);
        group.MapGet("/access-overview", ReadOverviewAsync);
        group.MapGet("/timeline", ReadTimelineAsync);
        app.MapGet("/api/admin/reports/money", ReadMoneyAsync).RequireAuthorization(ProviderSessions.StatusPolicy);
        app.MapGet("/api/admin/attention/finance", ReadFinanceAttentionAsync).RequireAuthorization(ProviderSessions.StatusPolicy);
        app.MapGet("/api/admin/attention/access", ReadAccessAttentionAsync).RequireAuthorization(ProviderSessions.StatusPolicy);
    }

    /// <summary>Every filter arrives as text so malformed inputs are judged only after live provider authority.</summary>
    private static async Task<IResult> ReadAccessAttentionAsync(
        HttpContext context,
        string? accountId,
        string? kind,
        string? itemId,
        string? endingWithinMinutes,
        string? ackAgeMinutes,
        string? limit,
        string? after,
        ReadAccessAttentionQueryHandler query)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
        {
            return CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);
        }

        return Respond(
            context,
            await query.ReadAsync(
                caller,
                new(accountId, kind, itemId, endingWithinMinutes, ackAgeMinutes, limit, after),
                context.RequestAborted));
    }

    /// <summary>Every filter arrives as text so malformed inputs are judged only after the live Billing grant.</summary>
    private static async Task<IResult> ReadFinanceAttentionAsync(
        HttpContext context,
        string? accountId,
        string? kind,
        string? limit,
        string? after,
        ReadFinanceAttentionQueryHandler query)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
        {
            return CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);
        }

        return Respond(
            context,
            await query.ReadAsync(
                caller,
                new(accountId, kind, limit, after),
                context.RequestAborted));
    }

    /// <summary>Every filter arrives as text so a malformed value is judged only after the live Finance grant.</summary>
    private static async Task<IResult> ReadMoneyAsync(HttpContext context, string? from, string? to, string? currency,
        string? accountId, string? limit, string? after, ReadMoneyReportQueryHandler query)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);
        return Respond(context, await query.ReadAsync(caller, new(from, to, currency, accountId, limit, after),
            context.RequestAborted));
    }

    private static async Task<IResult> ReadOverviewAsync(HttpContext context, Guid account, Guid? shop, int? limit, string? after,
        ReadAccessOverviewQueryHandler query)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);
        return Respond(context, await query.ReadAsync(caller, account, shop, limit ?? ReportingPartitions.DefaultPageSize, after,
            context.RequestAborted));
    }

    private static async Task<IResult> ReadTimelineAsync(HttpContext context, Guid account, Guid? shop, int? limit, string? after,
        ReadAccountTimelineQueryHandler query)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);
        return Respond(context, await query.ReadAsync(caller, account, shop, limit ?? ReportingPartitions.DefaultPageSize, after,
            context.RequestAborted));
    }

    private static IResult Respond<T>(HttpContext context, ErrorOr<T> result) =>
        result.IsError ? CatalogueDraftEndpoints.Problem(context, result.FirstError) : Results.Json(result.Value);
}
