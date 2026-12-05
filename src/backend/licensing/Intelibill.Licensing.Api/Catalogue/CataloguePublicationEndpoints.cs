using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Catalogue;

namespace Intelibill.Licensing.Api.Catalogue;

internal static class CataloguePublicationEndpoints
{
    internal static void MapCataloguePublication(this RouteGroupBuilder group)
    {
        const string trial = "/trial-policy/versions/{versionId:guid}";
        group.MapPost(trial + "/publish-preview", (HttpContext context, Guid versionId, AdminSignInHttp http,
            PublishTrialPolicyVersionHandler handler, TimeProvider clock) => MutateAsync<PrepareCataloguePublication>(
                context, http, clock, (caller, request, ct) => handler.PrepareAsync(caller, versionId, request, ct)));
        group.MapPost(trial + "/publish", (HttpContext context, Guid versionId, AdminSignInHttp http,
            PublishTrialPolicyVersionHandler handler, TimeProvider clock) => MutateAsync<ConfirmCataloguePublication>(
                context, http, clock, (caller, request, ct) => handler.ConfirmAsync(caller, versionId, request, ct)));
        const string plan = "/plans/{planId:guid}/versions/{versionId:guid}";
        group.MapPost(plan + "/publish-preview", (HttpContext context, Guid planId, Guid versionId, AdminSignInHttp http,
            PublishPlanVersionHandler handler, TimeProvider clock) => MutateAsync<PrepareCataloguePublication>(
                context, http, clock, (caller, request, ct) => handler.PrepareAsync(caller, planId, versionId, request, ct)));
        group.MapPost(plan + "/publish", (HttpContext context, Guid planId, Guid versionId, AdminSignInHttp http,
            PublishPlanVersionHandler handler, TimeProvider clock) => MutateAsync<ConfirmCataloguePublication>(
                context, http, clock, (caller, request, ct) => handler.ConfirmAsync(caller, planId, versionId, request, ct)));
        group.MapGet("/catalogue/history", HistoryAsync);
        group.MapGet("/catalogue/operations/{operationKey:guid}", RecoverAsync);
    }

    private static async Task<IResult> HistoryAsync(HttpContext context, ReadCatalogueHistoryHandler handler, Guid? after)
    {
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
        {
            return CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);
        }

        var page = await handler.HandleAsync(caller, after, context.RequestAborted);
        return page.IsError ? CatalogueDraftEndpoints.Problem(context, page.FirstError) : Results.Ok(page.Value);
    }

    private static async Task<IResult> RecoverAsync(
        HttpContext context,
        Guid operationKey,
        CataloguePublicationOperation handler,
        TimeProvider clock)
    {
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
        {
            return CatalogueDraftEndpoints.Problem(context, AdminRefreshErrors.SessionEnded);
        }

        return Respond(context, clock, await handler.RecoverAsync(caller, operationKey, context.RequestAborted));
    }

    private static async Task<IResult> MutateAsync<T>(
        HttpContext context,
        AdminSignInHttp http,
        TimeProvider clock,
        Func<AdminSessionCaller, T?, CancellationToken, Task<ErrorOr<CataloguePublicationView>>> execute)
        where T : class
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(context, http) is { } refused)
        {
            return refused;
        }

        var body = await CatalogueDraftEndpoints.ReadAsync<T>(context);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        return Respond(context, clock, await execute(body.Caller!, body.Value, CancellationToken.None));
    }

    private static IResult Respond(HttpContext context, TimeProvider clock, ErrorOr<CataloguePublicationView> result)
    {
        if (!result.IsError)
        {
            return Results.Ok(result.Value);
        }

        var error = result.FirstError;
        if (error.NumericType == 429 && error.Metadata?["retryAt"] is DateTimeOffset retryAt)
        {
            return BootstrapHttp.Throttled(context, retryAt, clock.GetUtcNow(), error.Code);
        }

        return CatalogueDraftEndpoints.Problem(context, error);
    }
}
