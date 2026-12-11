using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Catalogue;

/// <summary>
/// Provider-only draft catalogue. Reads and writes need a live provider session whose administrator holds the
/// persisted Licensing Manager grant; writes also need the admin origin and CSRF proof and read their own bounded
/// strict JSON body. Drafts never leave here.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.CataloguePolicy)]
public sealed class CatalogueDraftController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    [HttpGet("plans")]
    public async Task<IResult> ListPlansAsync([FromQuery] Guid? cursor)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ListPlanDraftsQuery(caller, cursor);
        var result = await bus.InvokeAsync<ErrorOr<PlanPage>>(query, HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPut("plans/{planId:guid}/draft")]
    public async Task<IResult> SavePlanAsync([FromRoute] Guid planId)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<PlanDraftRequest>(HttpContext);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        var command = new SavePlanDraftCommand(body.Caller!, planId, body.Value);
        // Saves complete even if the client disconnects, so a confirmed change is never half-applied: they ignore the
        // request token.
        var result = await bus.InvokeAsync<ErrorOr<PlanDraftSaved>>(command, CancellationToken.None);
        return result.IsError ? LicensingProblems.Problem(
            HttpContext,
            result.FirstError)
            : Results.Json(result.Value.Item, statusCode: result.Value.Created ? 201 : 200);
    }

    [HttpGet("trial-policy/draft")]
    public async Task<IResult> GetTrialAsync()
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadTrialPolicyDraftQuery(caller);
        var result = await bus.InvokeAsync<ErrorOr<TrialDraftEnvelope>>(query, HttpContext.RequestAborted);
        return result.IsError ? LicensingProblems.Problem(HttpContext, result.FirstError) : Results.Ok(result.Value);
    }

    [HttpPut("trial-policy/draft")]
    public async Task<IResult> SaveTrialAsync()
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<TrialPolicyDraftRequest>(HttpContext);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        var command = new SaveTrialPolicyDraftCommand(body.Caller!, body.Value);
        var result = await bus.InvokeAsync<ErrorOr<TrialDraftSaved>>(command, CancellationToken.None);
        return result.IsError ? LicensingProblems.Problem(
            HttpContext,
            result.FirstError)
            : Results.Json(result.Value.Body, statusCode: result.Value.Created ? 201 : 200);
    }
}
