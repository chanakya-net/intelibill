using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Api.Audit;
using Intelibill.Licensing.Api.Bootstrap;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// Recovery-code and reviewed-reset redemption (anonymous, password plus one-use proof) and the
/// owner's reviewed reset. Origin and CSRF precede the budget, the budget precedes any credential check.
/// </summary>
[Route("api/admin")]
public sealed partial class AdminRecoveryController(
    IMessageBus bus,
    AdminSignInHttp http,
    IAdminSignInBudget budget,
    TimeProvider clock,
    ILoggerFactory loggers) : ControllerBase
{
    private const int MaxRequestBytes = 4096;

    private readonly ILogger logger = loggers.CreateLogger(AdminIdentityLogCategories.Recovery);

    [HttpPost("auth/recovery/code")]
    [AllowAnonymous]
    public Task<IResult> RedeemCodeAsync() => RedeemAsync(request =>
        new RedeemRecoveryCodeCommand(request?.Email, request?.Password, request?.RecoveryCode, request?.ContinuationKey));

    [HttpPost("auth/recovery/reset")]
    [AllowAnonymous]
    public Task<IResult> RedeemResetAsync() => RedeemAsync(request =>
        new RedeemRecoveryResetCommand(request?.Email, request?.Password, request?.ResetToken));

    [HttpPost("auth/recovery/continue")]
    [AllowAnonymous]
    public Task<IResult> ContinueAsync() => RedeemAsync(request =>
        new ContinueRecoveryEnrollmentCommand(request?.Email, request?.Password, request?.ContinuationKey));

    [HttpPost("recovery/resets")]
    [Authorize(Policy = ProviderSessions.RecoveryPolicy)]
    [AuditDenial(BootstrapAuditAction.RecoveryResetDenied)]
    public async Task<IResult> ReviewAsync()
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        var caller = ProviderSessions.ReadCaller(User);
        if (origin is null || caller is null || !http.AcceptsMutation(HttpContext, origin))
        {
            await AdminAuditAccessDeniedHandler.RecordAsync(
                HttpContext,
                BootstrapAuditAction.RecoveryResetDenied,
                AuditReason.RequestRejected);
            return InvitationRequestGate.Refused(HttpContext);
        }
        if (Oversized(HttpContext) is { } tooLarge)
        {
            return tooLarge;
        }

        var now = clock.GetUtcNow();
        if (await budget.TakeAsync(Digest("recovery-review:" + caller.AdminId), now, HttpContext.RequestAborted) is { } retryAt)
        {
            return BootstrapHttp.Throttled(HttpContext, retryAt, now, Errors.Admin.Throttled);
        }

        var request = await ReadAsync<ReviewRequest>(HttpContext);
        var review = new AdminRecoveryReview(
            request?.Email,
            request?.Reason,
            request?.Verification,
            request?.EvidenceReference,
            request?.Confirmed);
        var command = new ReviewRecoveryResetCommand(caller, review);
        var result = await bus.InvokeAsync<ErrorOr<IssuedRecoveryReset>>(command, CancellationToken.None);
        if (result.IsError)
        {
            return Problem(HttpContext, result.FirstError, logger);
        }

        LogReviewed(logger, result.Value.RecoveryId);
        return Results.Json(
            new
            {
                recoveryId = result.Value.RecoveryId,
                resetToken = result.Value.ResetToken,
                expiresAt = result.Value.ExpiresAt,
            },
            statusCode: StatusCodes.Status201Created);
    }

    private async Task<IResult> RedeemAsync(Func<RedeemRequest?, object> redeem)
    {
        var origin = await http.ReadOriginAsync(HttpContext);
        if (origin is null)
        {
            return LicensingProblems.Problem(HttpContext, Errors.Admin.SignInUnavailable);
        }

        if (!http.AcceptsMutation(HttpContext, origin))
        {
            return InvitationRequestGate.Refused(HttpContext);
        }

        if (Oversized(HttpContext) is { } tooLarge)
        {
            return tooLarge;
        }

        var request = await ReadAsync<RedeemRequest>(HttpContext);
        var now = clock.GetUtcNow();
        var subject = "recovery:" + (BootstrapValidation.NormalizeEmail(request?.Email) ?? "");
        if (await budget.TakeAsync(Digest(subject), now, HttpContext.RequestAborted) is { } retryAt)
        {
            return BootstrapHttp.Throttled(HttpContext, retryAt, now, Errors.Admin.Throttled);
        }

        // Once accepted, the attempt completes even if the browser disconnects: a consumed proof is never lost.
        var result = await bus.InvokeAsync<ErrorOr<EnrollmentGrant>>(redeem(request), CancellationToken.None);
        if (result.IsError)
        {
            return Problem(HttpContext, result.FirstError, logger);
        }

        LogRecovered(logger);
        AdminSignInHttp.ClearSession(HttpContext, origin);
        return BootstrapHttp.Enrollment(HttpContext, origin, result.Value);
    }

    private static IResult? Oversized(HttpContext context)
    {
        if (context.Request.ContentLength > MaxRequestBytes)
        {
            return LicensingProblems.Problem(context, 413, Errors.Admin.RequestTooLarge);
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaxRequestBytes;
        }

        return null;
    }

    private static string Digest(string subject) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subject)));

    private static IResult Problem(
        HttpContext context,
        Error error,
        ILogger logger)
    {
        LogRefused(logger, error.Code);
        return LicensingProblems.Problem(context, error);
    }

    private static async Task<T?> ReadAsync<T>(HttpContext context) where T : class
    {
        if (!context.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Outcome codes and identifiers only: never the email, password, code, token or evidence.
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Admin recovery accepted; MFA enrollment pending.")]
    private static partial void LogRecovered(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Admin recovery reset {RecoveryId} reviewed.")]
    private static partial void LogReviewed(ILogger logger, Guid recoveryId);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "Admin recovery request refused ({Outcome}).")]
    private static partial void LogRefused(ILogger logger, string outcome);

    private sealed class RedeemRequest
    {
        public string? Email { get; init; }
        public string? Password { get; init; }
        public string? RecoveryCode { get; init; }
        public string? ResetToken { get; init; }
        public string? ContinuationKey { get; init; }
    }

    private sealed class ReviewRequest
    {
        public string? Email { get; init; }
        public string? Reason { get; init; }
        public string? Verification { get; init; }
        public string? EvidenceReference { get; init; }
        public bool? Confirmed { get; init; }
    }
}
