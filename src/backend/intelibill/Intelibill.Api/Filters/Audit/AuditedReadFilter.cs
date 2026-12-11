using System.Globalization;
using Intelibill.Api.Extensions;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Errors;
using Intelibill.Infrastructure.Services.Audit;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Intelibill.Api.Filters.Audit;

/// <summary>
/// Global fail-closed result filter for sensitive reads:
/// 1. Every <see cref="FileResult"/> must carry <see cref="AuditedReadAttribute"/> or
///    <see cref="NotAuditedReadAttribute"/>; unmarked results or outbox write failures dispose any
///    opened stream and return HTTP 503 through the safe error path.
/// 2. Successful (2xx) non-file report GET actions marked <see cref="AuditedReadAttribute"/>
///    record a read event before sending the response and fail closed with HTTP 503 on write failure.
/// Supports both shop-scoped (<c>audit_outbox</c>) and account-scoped (<c>identity_audit_outbox</c>) reads.
/// </summary>
internal sealed partial class AuditedReadFilter(
    IAuditContext auditContext,
    IAuditOutboxWriter outboxWriter,
    IIdentityAuditOutboxWriter identityOutboxWriter,
    AuditEventWriter eventWriter,
    TimeProvider clock,
    AuditMetrics metrics,
    ILogger<AuditedReadFilter> logger) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(
        ResultExecutingContext context,
        ResultExecutionDelegate next)
    {
        var metadata = context.ActionDescriptor.EndpointMetadata;
        var audited = metadata.OfType<AuditedReadAttribute>().FirstOrDefault();
        var excluded = metadata.OfType<NotAuditedReadAttribute>().FirstOrDefault();

        if (context.Result is FileResult fileResult)
        {
            await HandleFileResultAsync(context, fileResult, audited, excluded, next);
            return;
        }

        if (audited is null || excluded is not null || !IsSuccessfulNonFileResult(context.Result))
        {
            await next();
            return;
        }

        if (!await TryRecordScopedAsync(context, fileResult: null, audited))
        {
            await FailClosedAsync(context, fileResult: null, next);
            return;
        }

        await next();
    }

    private async Task HandleFileResultAsync(
        ResultExecutingContext context,
        FileResult fileResult,
        AuditedReadAttribute? audited,
        NotAuditedReadAttribute? excluded,
        ResultExecutionDelegate next)
    {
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

        if (!await TryRecordScopedAsync(context, fileResult, audited))
        {
            await FailClosedAsync(context, fileResult, next);
            return;
        }

        await next();
    }

    private Task<bool> TryRecordScopedAsync(
        ResultExecutingContext context,
        FileResult? fileResult,
        AuditedReadAttribute audited) =>
        audited.Scope == AuditReadScope.Account
            ? TryRecordAccountAsync(context, fileResult, audited)
            : TryRecordShopAsync(context, fileResult, audited);

    private async Task<bool> TryRecordShopAsync(
        ResultExecutingContext context,
        FileResult? fileResult,
        AuditedReadAttribute audited)
    {
        var shopId = auditContext.ActiveShopId;
        if (!shopId.HasValue || shopId.Value == Guid.Empty)
        {
            LogMissingShopContext(logger, context.ActionDescriptor.DisplayName ?? "unknown", audited.Action);
            return false;
        }

        try
        {
            var entityId = ResolveEntityId(context, audited, shopId.Value);
            var eventContext = BuildContext(context, fileResult, audited, entityId);
            var staged = new StagedAuditEvent(
                shopId.Value,
                audited.Action,
                AuditCategory.Read,
                new AuditEntityRef(audited.EntityType, entityId),
                Context: eventContext);

            var serialized = eventWriter.Write(staged, auditContext, clock.GetUtcNow());
            await outboxWriter.WriteAsync(serialized, context.HttpContext.RequestAborted);
            return true;
        }
#pragma warning disable CA1031 // Keep the existing audit failure policy for unexpected exceptions.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogRecordingFailed(logger, audited.Action, ex.GetType().Name);
            return false;
        }
    }

    private async Task<bool> TryRecordAccountAsync(
        ResultExecutingContext context,
        FileResult? fileResult,
        AuditedReadAttribute audited)
    {
        var userId = auditContext.UserId;
        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            LogMissingUserContext(logger, context.ActionDescriptor.DisplayName ?? "unknown", audited.Action);
            return false;
        }

        try
        {
            var entityId = ResolveEntityId(context, audited, userId.Value);
            var eventContext = BuildContext(context, fileResult, audited, entityId);
            var staged = new StagedIdentityAuditEvent(
                userId.Value,
                audited.Action,
                AuditCategory.Read,
                new AuditEntityRef(audited.EntityType, entityId),
                Context: eventContext,
                ActorOverride: new AuditActor(AuditActorKind.User, userId.Value, null, null));

            var serialized = eventWriter.WriteIdentity(staged, auditContext, clock.GetUtcNow());
            await identityOutboxWriter.WriteAsync(serialized, context.HttpContext.RequestAborted);
            return true;
        }
#pragma warning disable CA1031 // Keep the existing audit failure policy for unexpected exceptions.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogRecordingFailed(logger, audited.Action, ex.GetType().Name);
            return false;
        }
    }

    private async Task FailClosedAsync(
        ResultExecutingContext context,
        FileResult? fileResult,
        ResultExecutionDelegate next)
    {
        if (fileResult is not null)
        {
            await DisposeFileStreamAsync(fileResult);
        }

        metrics.RecordReadRecordingFailure();
        context.Result = Errors.Audit.RecordingUnavailable.ToUnavailableResult();
        await next();
    }

    private static bool IsSuccessfulNonFileResult(IActionResult result) =>
        result switch
        {
            OkObjectResult or OkResult => true,
            ObjectResult objectResult => objectResult.StatusCode is null or (>= 200 and < 300),
            JsonResult jsonResult => jsonResult.StatusCode is null or (>= 200 and < 300),
            ContentResult contentResult => contentResult.StatusCode is null or (>= 200 and < 300),
            StatusCodeResult statusResult => statusResult.StatusCode is >= 200 and < 300,
            _ => false,
        };

    private static string ResolveEntityId(
        ResultExecutingContext context,
        AuditedReadAttribute audited,
        Guid fallbackScopeId)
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

        return fallbackScopeId.ToString("D");
    }

    private static Dictionary<string, string?> BuildContext(
        ResultExecutingContext context,
        FileResult? fileResult,
        AuditedReadAttribute audited,
        string entityId)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(audited.ExportKind))
        {
            map["exportKind"] = audited.ExportKind;
        }

        if (!string.IsNullOrWhiteSpace(audited.ReportKind))
        {
            map["report"] = audited.ReportKind;
        }

        if (!string.IsNullOrWhiteSpace(fileResult?.ContentType))
        {
            map["contentType"] = fileResult.ContentType;
        }

        AddEntityContext(map, audited, entityId);
        AddRouteContext(map, context);
        AddSafeReportQueryContext(map, context, audited);

        return map;
    }

    private static void AddEntityContext(
        Dictionary<string, string?> map,
        AuditedReadAttribute audited,
        string entityId)
    {
        if (string.Equals(audited.EntityType, "ExportJob", StringComparison.Ordinal))
        {
            map["jobId"] = entityId;
        }
        else if (string.Equals(audited.EntityType, "TallyExportBatch", StringComparison.Ordinal)
            && Guid.TryParse(entityId, out _))
        {
            map["batchId"] = entityId;
        }
    }

    private static void AddRouteContext(Dictionary<string, string?> map, ResultExecutingContext context)
    {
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

        if (context.RouteData.Values.TryGetValue("accountId", out var accountId)
            && Guid.TryParse(accountId?.ToString(), out var parsedAccountId))
        {
            map["accountId"] = parsedAccountId.ToString("D");
        }

        if (context.RouteData.Values.TryGetValue("orderId", out var orderId)
            && Guid.TryParse(orderId?.ToString(), out var parsedOrderId))
        {
            map["orderId"] = parsedOrderId.ToString("D");
        }
    }

    private static void AddSafeReportQueryContext(
        Dictionary<string, string?> map,
        ResultExecutingContext context,
        AuditedReadAttribute audited)
    {
        if (string.IsNullOrWhiteSpace(audited.ReportKind))
        {
            return;
        }

        var query = context.HttpContext.Request.Query;
        if (!map.ContainsKey("period")
            && query.TryGetValue("period", out var queryPeriod)
            && IsSafePeriodToken(queryPeriod.ToString()))
        {
            map["period"] = queryPeriod.ToString().Trim();
        }

        if (query.TryGetValue("from", out var fromVal) && TryFormatDateParam(fromVal.ToString(), out var formattedFrom))
        {
            map["from"] = formattedFrom;
        }

        if (query.TryGetValue("to", out var toVal) && TryFormatDateParam(toVal.ToString(), out var formattedTo))
        {
            map["to"] = formattedTo;
        }
    }

    private static bool IsSafePeriodToken(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Length > 16)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryFormatDateParam(string raw, out string formatted)
    {
        if (DateOnly.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            formatted = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return true;
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
        {
            formatted = dto.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return true;
        }

        formatted = string.Empty;
        return false;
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
        Message = "Refused audited read {AuditAction} on action {ActionName} without an active shop context.")]
    private static partial void LogMissingShopContext(ILogger logger, string actionName, string auditAction);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Refused audited read {AuditAction} on action {ActionName} without an authenticated user context.")]
    private static partial void LogMissingUserContext(ILogger logger, string actionName, string auditAction);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Refused audited read {AuditAction} because audit outbox recording failed ({Cause}).")]
    private static partial void LogRecordingFailed(ILogger logger, string auditAction, string cause);
}
