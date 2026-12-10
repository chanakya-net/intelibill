using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Catalogue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Catalogue;

/// <summary>
/// Publishes trial policy and plan drafts (a preview, then a confirmation with a one-time code), lists the published
/// history and recovers a publication by its operation key, for a Licensing Manager (recent MFA re-checked in the
/// handlers). A preview or publication must pass the console's origin and CSRF gate and reads its own bounded strict
/// JSON body.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.CataloguePolicy)]
public sealed class CataloguePublicationController(AdminSignInHttp http, TimeProvider clock,
    PublishTrialPolicyVersionHandler trials, PublishPlanVersionHandler plans, ReadCatalogueHistoryHandler history,
    CataloguePublicationOperation operation) : ControllerBase
{
    private const string Trial = "trial-policy/versions/{versionId:guid}";
    private const string Plan = "plans/{planId:guid}/versions/{versionId:guid}";

    [HttpPost(Trial + "/publish-preview")]
    public Task<IResult> PreviewTrialAsync([FromRoute] Guid versionId) => MutateAsync<PrepareCataloguePublication>(
        (caller, request, ct) => trials.PrepareAsync(caller, versionId, request, ct));

    [HttpPost(Trial + "/publish")]
    public Task<IResult> PublishTrialAsync([FromRoute] Guid versionId) => MutateAsync<ConfirmCataloguePublication>(
        (caller, request, ct) => trials.ConfirmAsync(caller, versionId, request, ct));

    [HttpPost(Plan + "/publish-preview")]
    public Task<IResult> PreviewPlanAsync([FromRoute] Guid planId, [FromRoute] Guid versionId) =>
        MutateAsync<PrepareCataloguePublication>(
            (caller, request, ct) => plans.PrepareAsync(caller, planId, versionId, request, ct));

    [HttpPost(Plan + "/publish")]
    public Task<IResult> PublishPlanAsync([FromRoute] Guid planId, [FromRoute] Guid versionId) =>
        MutateAsync<ConfirmCataloguePublication>(
            (caller, request, ct) => plans.ConfirmAsync(caller, planId, versionId, request, ct));

    [HttpGet("catalogue/history")]
    public async Task<IResult> ReadHistoryAsync([FromQuery] Guid? after)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var page = await history.HandleAsync(caller, after, HttpContext.RequestAborted);
        return page.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, page.FirstError) : Results.Ok(page.Value);
    }

    [HttpGet("catalogue/operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid operationKey)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        return Respond(await operation.RecoverAsync(caller, operationKey, HttpContext.RequestAborted));
    }

    private async Task<IResult> MutateAsync<T>(
        Func<AdminSessionCaller, T?, CancellationToken, Task<ErrorOr<CataloguePublicationView>>> execute)
        where T : class
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<T>(HttpContext);
        if (body.Refusal is not null) return body.Refusal;
        return Respond(await execute(body.Caller!, body.Value, CancellationToken.None));
    }

    private IResult Respond(ErrorOr<CataloguePublicationView> result)
    {
        if (!result.IsError) return Results.Ok(result.Value);
        var error = result.FirstError;
        if (error.NumericType == 429 && error.Metadata?["retryAt"] is DateTimeOffset retryAt)
            return BootstrapHttp.Throttled(HttpContext, retryAt, clock.GetUtcNow(), error.Code);
        return CatalogueDraftEndpoints.Problem(HttpContext, error);
    }
}
