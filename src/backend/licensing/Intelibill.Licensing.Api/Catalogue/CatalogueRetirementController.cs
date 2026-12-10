using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Catalogue;

/// <summary>
/// Retires a published plan version and recovers a retirement by its operation key, for a Licensing Manager with
/// recent MFA (re-checked in the handler). A retirement must also pass the console's origin and CSRF gate and reads
/// its own bounded strict JSON body.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.CataloguePolicy)]
public sealed class CatalogueRetirementController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    private const string SessionHeader = "X-Admin-Session";

    [HttpPost("plans/{planId:guid}/versions/{versionId:guid}/retire")]
    public async Task<IResult> RetireAsync([FromRoute] Guid planId, [FromRoute] Guid versionId)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused) return refused;
        var body = await ProviderConsoleWrites.ReadAsync<RetirePlanVersion>(HttpContext);
        if (body.Refusal is not null) return body.Refusal;
        var caller = body.Caller!;
        if (!MatchesSession(HttpContext, caller))
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        var command = new RetirePlanVersionCommand(caller, planId, versionId, body.Value);
        // The retirement completes even if the client disconnects, so a confirmed change is never half-applied: it
        // ignores the request token.
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<PlanRetirementView>>(command, CancellationToken.None));
    }

    [HttpGet("catalogue/retirements/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid operationKey)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller || !MatchesSession(HttpContext, caller))
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        var query = new RecoverPlanRetirementQuery(caller, operationKey);
        return Respond(HttpContext, await bus.InvokeAsync<ErrorOr<PlanRetirementView>>(query, HttpContext.RequestAborted));
    }

    // Console requests pin the session confirmed by the tab so a cookie change cannot reassign a request.
    private static bool MatchesSession(HttpContext context, AdminSessionCaller caller) =>
        !context.Request.Headers.TryGetValue(SessionHeader, out var value)
        || Guid.TryParse(value.ToString(), out var sessionId) && sessionId == caller.SessionId;

    private static IResult Respond(HttpContext context, ErrorOr<PlanRetirementView> result) =>
        result.IsError ? LicensingProblems.Problem(context, result.FirstError) : Results.Ok(result.Value);
}
