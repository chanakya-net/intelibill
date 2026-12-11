using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.Catalogue;

/// <summary>
/// Publishes trial policy and plan drafts (a preview, then a confirmation with a one-time code), lists the published
/// history and recovers a publication by its operation key, for a Licensing Manager (recent MFA re-checked in the
/// handlers). A preview or publication must pass the console's origin and CSRF gate and reads its own bounded strict
/// JSON body.
/// </summary>
[Route("api/admin")]
[Authorize(Policy = ProviderSessions.CataloguePolicy)]
public sealed class CataloguePublicationController(
    IMessageBus bus,
    AdminSignInHttp http,
    TimeProvider clock)
    : ControllerBase
{
    private const string Trial = "trial-policy/versions/{versionId:guid}";
    private const string Plan = "plans/{planId:guid}/versions/{versionId:guid}";

    [HttpPost(Trial + "/publish-preview")]
    public Task<IResult> PreviewTrialAsync([FromRoute] Guid versionId) => MutateAsync<PrepareCataloguePublication>(
        (caller, request) => new PreviewTrialPolicyPublicationCommand(caller, versionId, request));

    [HttpPost(Trial + "/publish")]
    public Task<IResult> PublishTrialAsync([FromRoute] Guid versionId) => MutateAsync<ConfirmCataloguePublication>(
        (caller, request) => new PublishTrialPolicyVersionCommand(caller, versionId, request));

    [HttpPost(Plan + "/publish-preview")]
    public Task<IResult> PreviewPlanAsync([FromRoute] Guid planId, [FromRoute] Guid versionId) =>
        MutateAsync<PrepareCataloguePublication>(
            (caller, request) => new PreviewPlanPublicationCommand(caller, planId, versionId, request));

    [HttpPost(Plan + "/publish")]
    public Task<IResult> PublishPlanAsync([FromRoute] Guid planId, [FromRoute] Guid versionId) =>
        MutateAsync<ConfirmCataloguePublication>(
            (caller, request) => new PublishPlanVersionCommand(caller, planId, versionId, request));

    [HttpGet("catalogue/history")]
    public async Task<IResult> ReadHistoryAsync([FromQuery] Guid? after)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new ReadCatalogueHistoryQuery(caller, after);
        var page = await bus.InvokeAsync<ErrorOr<CatalogueHistoryPage>>(query, HttpContext.RequestAborted);
        return page.IsError ? LicensingProblems.Problem(HttpContext, page.FirstError) : Results.Ok(page.Value);
    }

    [HttpGet("catalogue/operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid operationKey)
    {
        if (ProviderSessions.ReadCaller(User) is not { } caller)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SessionEnded);
        }

        var query = new RecoverCataloguePublicationQuery(caller, operationKey);
        return Respond(await bus.InvokeAsync<ErrorOr<CataloguePublicationView>>(query, HttpContext.RequestAborted));
    }

    private async Task<IResult> MutateAsync<T>(Func<AdminSessionCaller, T?, object> message)
        where T : class
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        var body = await ProviderConsoleWrites.ReadAsync<T>(HttpContext);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }
        // Publication attempts persist their outcome even if the client disconnects. Previews retain the same
        // cancellation policy for contract parity, but publish nothing.
        var command = message(body.Caller!, body.Value);
        return Respond(await bus.InvokeAsync<ErrorOr<CataloguePublicationView>>(command, CancellationToken.None));
    }

    private IResult Respond(ErrorOr<CataloguePublicationView> result)
    {
        if (!result.IsError)
        {
            return Results.Ok(result.Value);
        }

        var error = result.FirstError;
        if (error.NumericType == 429 && error.Metadata?["retryAt"] is DateTimeOffset retryAt)
        {
            return BootstrapHttp.Throttled(HttpContext, retryAt, clock.GetUtcNow(), error);
        }

        return LicensingProblems.Problem(HttpContext, error);
    }
}
