using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Catalogue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Licensing.Api.Catalogue;

/// <summary>
/// Provider-only draft catalogue. Reads and writes need a live provider session whose administrator holds the
/// persisted Licensing Manager grant; writes also need the admin origin and CSRF proof and read their own bounded
/// strict JSON body. Drafts never leave here.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.CataloguePolicy)]
public sealed class CatalogueDraftController(AdminSignInHttp http, SavePlanDraftHandler plans,
    SaveTrialPolicyDraftHandler trials) : ControllerBase
{
    [HttpGet("plans")]
    public async Task<IResult> ListPlansAsync([FromQuery] Guid? cursor)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var result = await plans.ListAsync(caller, cursor, HttpContext.RequestAborted);
        return result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPut("plans/{planId:guid}/draft")]
    public async Task<IResult> SavePlanAsync([FromRoute] Guid planId)
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<PlanDraftRequest>(HttpContext);
        if (body.Refusal is not null) return body.Refusal;
        var result = await plans.SaveAsync(body.Caller!, planId, body.Value, CancellationToken.None);
        return result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError)
            : Results.Json(result.Value.Item, statusCode: result.Value.Created ? 201 : 200);
    }

    [HttpGet("trial-policy/draft")]
    public async Task<IResult> GetTrialAsync()
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
            return CatalogueDraftEndpoints.Problem(HttpContext, AdminRefreshErrors.SessionEnded);
        var result = await trials.GetAsync(caller, HttpContext.RequestAborted);
        return result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPut("trial-policy/draft")]
    public async Task<IResult> SaveTrialAsync()
    {
        if (await CatalogueDraftEndpoints.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await CatalogueDraftEndpoints.ReadAsync<TrialPolicyDraftRequest>(HttpContext);
        if (body.Refusal is not null) return body.Refusal;
        var result = await trials.SaveAsync(body.Caller!, body.Value, CancellationToken.None);
        return result.IsError ? CatalogueDraftEndpoints.Problem(HttpContext, result.FirstError)
            : Results.Json(result.Value.Body, statusCode: result.Value.Created ? 201 : 200);
    }
}
