using Intelibill.Licensing.Application.Common.Errors;
using ErrorOr;
using Intelibill.Licensing.Api.AdminIdentities;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Documents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
using static Intelibill.Licensing.Api.AdminIdentities.ProviderConsoleRequests;

namespace Intelibill.Licensing.Api.Documents;

/// <summary>
/// The provider-issued billing documents of one accepted order: the version list, the upload and its supersession with
/// their previews, and the recovery of a saved upload, through a real provider session. Writes need the admin origin and
/// CSRF proof; an upload is a bounded multipart body the action reads itself. A pinned console session header must
/// match the cookie's session. Authority and recent MFA are re-checked in the handler.
/// </summary>
[Route("api/admin/accounts/{account:guid}/orders/{order:guid}/billing-documents")]
[Authorize(Policy = ProviderSessions.PaymentPolicy)]
public sealed class AdminBillingDocumentController(IMessageBus bus, AdminSignInHttp http) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> ReadAsync([FromRoute] Guid account, [FromRoute] Guid order) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingDocumentList>>(

                new ReadBillingDocumentsQuery(caller, account, order, null),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpGet("before/{beforeVersion:int}")]
    public async Task<IResult> ReadBeforeAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromRoute] int beforeVersion) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingDocumentList>>(

                new ReadBillingDocumentsQuery(caller, account, order, beforeVersion),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    [HttpPost("preview")]
    public async Task<IResult> PreviewAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<BillingDocumentMetadata>(
            HttpContext,
            BillingDocumentMultipart.CommandLimit);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        var preview = await bus.InvokeAsync<ErrorOr<BillingDocumentPreview>>(

            new PreviewBillingDocumentUploadCommand(caller, account, order, body.Value),
            HttpContext.RequestAborted);
        return preview.IsError ? Problem(HttpContext, preview.FirstError) : Respond(HttpContext, preview);
    }

    [HttpPost]
    public async Task<IResult> UploadAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await BillingDocumentMultipart.ReadAsync(HttpContext);
        if (body.IsError)
        {
            return Problem(HttpContext, body.FirstError);
        }

        var input = body.Value;
        // A started upload completes even if the client disconnects, so a confirmed change is never half-applied: it
        // ignores the request token.
        var result = await bus.InvokeAsync<ErrorOr<BillingDocumentUpload>>(

            new UploadBillingDocumentCommand(caller, account, order, input.Command, input.FileName, input.Content),
            CancellationToken.None);
        return result.IsError ? Problem(
            HttpContext,
            result.FirstError)
            : Respond<BillingDocumentVersionView>(HttpContext, result.Value.Document, result.Value.Created ? 201 : 200);
    }

    [HttpPost("{predecessor:guid}/supersede/preview")]
    public async Task<IResult> PreviewSupersedeAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] Guid predecessor)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await ProviderConsoleWrites.ReadAsync<SupersedeBillingDocumentMetadata>(
            HttpContext,
            BillingDocumentMultipart.SupersedeCommandLimit);
        if (body.Refusal is not null)
        {
            return body.Refusal;
        }

        var preview = await bus.InvokeAsync<ErrorOr<BillingDocumentSupersessionPreview>>(

            new PreviewBillingDocumentSupersessionCommand(caller, account, order, predecessor, body.Value),
            HttpContext.RequestAborted);
        return preview.IsError ? Problem(HttpContext, preview.FirstError) : Respond(HttpContext, preview);
    }

    [HttpPost("{predecessor:guid}/supersede")]
    public async Task<IResult> SupersedeAsync(
        [FromRoute] Guid account,
        [FromRoute] Guid order,
        [FromRoute] Guid predecessor)
    {
        if (await ProviderConsoleWrites.AcceptAsync(HttpContext, http) is { } refused)
        {
            return refused;
        }

        if (Caller(HttpContext) is not { } caller)
        {
            return SessionEnded(HttpContext);
        }

        var body = await BillingDocumentMultipart.ReadSupersedeAsync(HttpContext);
        if (body.IsError)
        {
            return Problem(HttpContext, body.FirstError);
        }

        var input = body.Value;
        // A started correction completes even if the client disconnects, so a confirmed change is never half-applied:
        // it ignores the request token.
        var result = await bus.InvokeAsync<ErrorOr<BillingDocumentUpload>>(

            new SupersedeBillingDocumentCommand(
                caller,
                account,
                order,
                predecessor,
                input.Command,
                input.FileName,
                input.Content),
            CancellationToken.None);
        return result.IsError ? Problem(
            HttpContext,
            result.FirstError)
            : Respond<BillingDocumentVersionView>(HttpContext, result.Value.Document, result.Value.Created ? 201 : 200);
    }

    [HttpGet("operations/{operationKey:guid}")]
    public async Task<IResult> RecoverAsync([FromRoute] Guid account, [FromRoute] Guid order, [FromRoute] Guid operationKey) =>
        Caller(HttpContext) is { } caller
            ? Respond(
                HttpContext,
                await bus.InvokeAsync<ErrorOr<BillingDocumentVersionView>>(

                new RecoverBillingDocumentUploadQuery(caller, account, order, operationKey),
                HttpContext.RequestAborted))
            : SessionEnded(HttpContext);

    // Size and media type refusals keep their own statuses; every other refusal answers as the catalogue maps it.
    private static IResult Problem(HttpContext context, Error error) => error.Code switch
    {
        _ when error.Code == Errors.BillingDocument.TooLarge.Code => LicensingProblems.Problem(context, 413, error.Code, error.Description),
        _ when error.Code == Errors.BillingDocument.MediaTypeUnsupported.Code => LicensingProblems.Problem(
            context,
            415,
            error.Code,
            error.Description),
        _ => LicensingProblems.Problem(context, error),
    };
}
