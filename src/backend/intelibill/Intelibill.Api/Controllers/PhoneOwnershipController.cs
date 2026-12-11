using Intelibill.Application.Common.Licensing;
using System.Globalization;
using System.Security.Claims;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Intelibill.Api.Controllers;

/// <summary>
/// Verified phone authentication. One endpoint pair per purpose rather than a purpose field, so a
/// request cannot be pointed at a different flow than the one it was rate-limited and reasoned
/// about as.
/// </summary>
[ApiController]
[Route("api/auth/phone")]
public sealed class PhoneOwnershipController(IPhoneOwnershipService phones, IPhoneAuthPolicy policy) : ControllerBase
{
    /// <summary>
    /// Whether this deployment offers phone sign-in at all, so a client can hide the option rather
    /// than lead somebody into a route that will refuse them.
    /// </summary>
    [HttpGet("availability")]
    [LicenceAction(LicenceAction.Authentication)]
    public IActionResult Availability() => Ok(new { enabled = policy.Enabled });

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("enrollment/request")]
    [RateLimit(Limit = 5, PeriodInMinutes = 15, BackoffMinutes = 15, Subject = RateLimitSubject.Destination, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> RequestEnrollment(PhoneChallengeRequest request, CancellationToken ct) =>
        Receipt(await phones.RequestEnrollmentAsync(request.PhoneNumber, ct));
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("enrollment/confirm")]
    [RateLimit(Limit = 10, PeriodInMinutes = 15, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> ConfirmEnrollment(PhoneEnrollmentConfirmation request, CancellationToken ct) =>
        Session(await phones.ConfirmEnrollmentAsync(request.ChallengeId, request.Code, request.FirstName, request.LastName, ct));
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("login/request")]
    [RateLimit(Limit = 5, PeriodInMinutes = 15, BackoffMinutes = 15, Subject = RateLimitSubject.Destination, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> RequestLogin(PhoneChallengeRequest request, CancellationToken ct) =>
        Receipt(await phones.RequestLoginAsync(request.PhoneNumber, ct));
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("login/confirm")]
    [RateLimit(Limit = 10, PeriodInMinutes = 15, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> ConfirmLogin(PhoneConfirmationRequest request, CancellationToken ct) =>
        Session(await phones.ConfirmLoginAsync(request.ChallengeId, request.Code, ct));
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [Authorize]
    [HttpPost("change/request")]
    [RateLimit(Limit = 5, PeriodInMinutes = 15, BackoffMinutes = 15, Subject = RateLimitSubject.Destination, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> RequestChange(PhoneChangeRequest request, CancellationToken ct) =>
        Receipt(await phones.RequestPhoneChangeAsync(Actor, Version, request.PhoneNumber, request.ReauthProof, ct));
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [Authorize]
    [HttpPost("change/confirm")]
    [RateLimit(Limit = 10, PeriodInMinutes = 15, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> ConfirmChange(PhoneConfirmationRequest request, CancellationToken ct)
    {
        var result = await phones.ConfirmPhoneChangeAsync(Actor, Version, request.ChallengeId, request.Code, ct);
        return result.IsError && result.FirstError.Type == ErrorType.Failure
            ? result.FirstError.ToUnavailableResult()
            : result.ToActionResult(_ => Ok(new { message = "Phone number updated. Please sign in again." }));
    }
#pragma warning restore CA1062

    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private long Version => long.Parse(User.FindFirstValue("security_version")!, CultureInfo.InvariantCulture);

    /// <summary>
    /// Accepted whether or not a code was actually queued. The receipt's shape is the same either
    /// way, so this endpoint cannot be used to find out which numbers have accounts behind them.
    /// </summary>
    private IActionResult Receipt(ErrorOr<PhoneChallengeReceipt> result) =>
        result.IsError && result.FirstError.Type == ErrorType.Failure
            ? result.FirstError.ToUnavailableResult()
            : result.ToActionResult(Accepted);

    private IActionResult Session<T>(ErrorOr<T> result) =>
        result.IsError && result.FirstError.Type == ErrorType.Failure
            ? result.FirstError.ToUnavailableResult()
            : result.ToActionResult(value => Ok(value));
}

public sealed record PhoneChallengeRequest(string PhoneNumber) : IRateLimitSubject
{
    string? IRateLimitSubject.Subject => PhoneNumber;
}

public sealed record PhoneConfirmationRequest(Guid ChallengeId, string Code);

public sealed record PhoneEnrollmentConfirmation(Guid ChallengeId, string Code, string FirstName, string LastName);

public sealed record PhoneChangeRequest(string PhoneNumber, string? ReauthProof = null) : IRateLimitSubject
{
    string? IRateLimitSubject.Subject => PhoneNumber;
}
