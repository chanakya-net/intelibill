using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Intelibill.Api.Filters.Audit;

/// <summary>
/// Global fail-closed result filter for sensitive file downloads. Every <see cref="FileResult"/>
/// must come from an action marked <see cref="AuditedReadAttribute"/> or
/// <see cref="NotAuditedReadAttribute"/>; unmarked results or outbox write failures dispose any
/// opened stream and return HTTP 503 through the safe error path.
/// </summary>
internal sealed partial class AuditedReadFilter(
    IAuditContext auditContext,
    IAuditOutboxWriter outboxWriter,
    AuditEventWriter eventWriter,
    TimeProvider clock,
    AuditMetrics metrics,
    ILogger<AuditedReadFilter> logger) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(
        ResultExecutingContext context,
        ResultExecutionDelegate next)
    {
        if (context.Result is not FileResult fileResult)
        {
            await next();
            return;
        }

        var metadata = context.ActionDescriptor.EndpointMetadata;
        var audited = metadata.OfType<AuditedReadAttribute>().FirstOrDefault();
        var excluded = metadata.OfType<NotAuditedReadAttribute>().FirstOrDefault();

        if (excluded is not null && audited is null)
        {
            await next();
            return;
        }

        if (audited is null || excluded is not null)
        {
            LogUnmarkedFileResult(logger, context.ActionDescriptor.DisplayName ?? "unknown");
            await FailClosedAsync(context, fileResult, next);
            return;
        }

        var shopId = auditContext.ActiveShopId;
        if (!shopId.HasValue || shopId.Value == Guid.Empty)
        {
            LogMissingShopContext(logger, context.ActionDescriptor.DisplayName ?? "unknown", audited.Action);
            await FailClosedAsync(context, fileResult, next);
            return;
        }

        if (!await TryRecordAsync(context, fileResult, audited, shopId.Value))
        {
            await FailClosedAsync(context, fileResult, next);
            return;
        }

        await next();
    }

    private async Task<bool> TryRecordAsync(
        ResultExecutingContext context,
        FileResult fileResult,
        AuditedReadAttribute audited,
        Guid shopId)
    {
        try
        {
            var entityId = ResolveEntityId(context, audited, shopId);
            var eventContext = BuildContext(context, fileResult, audited, entityId);
            var staged = new StagedAuditEvent(
                shopId,
                audited.Action,
                AuditCategory.Read,
                new AuditEntityRef(audited.EntityType, entityId),
                Context: eventContext);

            var serialized = eventWriter.Write(staged, auditContext, clock.GetUtcNow());
            await outboxWriter.WriteAsync(serialized, context.HttpContext.RequestAborted);
            return true;
        }
        catch (Exception ex)
        {
            LogRecordingFailed(logger, audited.Action, ex.GetType().Name);
            return false;
        }
    }

    private async Task FailClosedAsync(
        ResultExecutingContext context,
        FileResult fileResult,
        ResultExecutionDelegate next)
    {
        await DisposeFileStreamAsync(fileResult);
        metrics.RecordReadRecordingFailure();
        context.Result = Errors.Audit.RecordingUnavailable.ToUnavailableResult();
        await next();
    }

    private static string ResolveEntityId(
        ResultExecutingContext context,
        AuditedReadAttribute audited,
        Guid shopId)
    {
        if (!string.IsNullOrWhiteSpace(audited.EntityIdRouteKey)
            && context.RouteData.Values.TryGetValue(audited.EntityIdRouteKey, out var routeValue)
            && routeValue?.ToString() is { Length: > 0 } rawId)
        {
            return rawId;
        }

        if (context.HttpContext.Response.Headers.TryGetValue("X-Tally-Batch-Id", out var batchHeader)
            && batchHeader.ToString() is { Length: > 0 } batchId)
        {
            return batchId;
        }

        return shopId.ToString("D");
    }

    private static Dictionary<string, string?> BuildContext(
        ResultExecutingContext context,
        FileResult fileResult,
        AuditedReadAttribute audited,
        string entityId)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(audited.ExportKind))
        {
            map["exportKind"] = audited.ExportKind;
        }

        if (!string.IsNullOrWhiteSpace(fileResult.ContentType))
        {
            map["contentType"] = fileResult.ContentType;
        }

        if (string.Equals(audited.EntityType, "ExportJob", StringComparison.Ordinal))
        {
            map["jobId"] = entityId;
        }
        else if (string.Equals(audited.EntityType, "TallyExportBatch", StringComparison.Ordinal)
            && Guid.TryParse(entityId, out _))
        {
            map["batchId"] = entityId;
        }

        if (context.RouteData.Values.TryGetValue("returnType", out var returnType)
            && returnType?.ToString() is { Length: > 0 } rt)
        {
            map["returnType"] = rt;
        }

        if (context.RouteData.Values.TryGetValue("period", out var period)
            && period?.ToString() is { Length: > 0 } p)
        {
            map["period"] = p;
        }

        return map;
    }

    private static async Task DisposeFileStreamAsync(FileResult fileResult)
    {
        if (fileResult is FileStreamResult streamResult)
        {
            await streamResult.FileStream.DisposeAsync();
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Refused unmarked or ambiguously marked FileResult on action {ActionName}.")]
    private static partial void LogUnmarkedFileResult(ILogger logger, string actionName);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Refused audited FileResult {AuditAction} on action {ActionName} without an active shop context.")]
    private static partial void LogMissingShopContext(ILogger logger, string actionName, string auditAction);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Refused audited FileResult {AuditAction} because audit outbox recording failed ({Cause}).")]
    private static partial void LogRecordingFailed(ILogger logger, string auditAction, string cause);
}
