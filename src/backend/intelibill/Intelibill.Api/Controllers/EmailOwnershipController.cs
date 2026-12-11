using Intelibill.Application.Common.Licensing;
using System.Globalization;
using System.Security.Claims;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace Intelibill.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class EmailOwnershipController(IEmailOwnershipService ownership) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private long Version => long.Parse(User.FindFirstValue("security_version")!, CultureInfo.InvariantCulture);
    private IActionResult AcceptedRequest(ErrorOr<Guid> result)
    {
        if (result.IsError && result.FirstError.Type == ErrorType.Failure)
        {
            return Problem(statusCode: 503, title: result.FirstError.Code, detail: result.FirstError.Description);
        }

        return result.ToActionResult(
            _ => Accepted(new { message = "If this address is eligible, a verification email will arrive shortly." }));
    }
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("enrollment/email/request")]
    [RateLimit(Limit = 5, PeriodInMinutes = 15, BackoffMinutes = 15, Subject = RateLimitSubject.Destination, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> RequestEmail(
        EmailOwnershipRequest request,
        CancellationToken ct) => AcceptedRequest(await ownership.RequestAsync(request.Email, ct));
#pragma warning restore CA1062
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("enrollment/email/confirm")]
    [RateLimit(Limit = 10, PeriodInMinutes = 15, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> ConfirmEnrollment(EmailEnrollmentConfirmation request, CancellationToken ct) =>
        (await ownership.ConfirmEnrollmentAsync(
            request.ChallengeId,
            request.Token,
            request.Password,
            request.FirstName,
            request.LastName,
            ct)).ToActionResult(Ok);
#pragma warning restore CA1062
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [Authorize]
    [HttpPost("reauthenticate")]
    [RateLimit(Limit = 5, PeriodInMinutes = 15, BackoffMinutes = 15, Subject = RateLimitSubject.Account, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> Reauthenticate(ReauthenticationRequest request, CancellationToken ct) =>
        (await ownership.ReauthenticateAsync(Actor, Version, request.Password, ct)).ToActionResult(Ok);
#pragma warning restore CA1062
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [Authorize]
    [HttpPost("email-change/request")]
    [RateLimit(Limit = 5, PeriodInMinutes = 15, BackoffMinutes = 15, Subject = RateLimitSubject.Destination, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> RequestChange(
        EmailChangeRequest request,
        CancellationToken ct) => AcceptedRequest(
            await ownership.RequestEmailChangeAsync(Actor, Version, request.Email, request.ReauthProof, ct));
#pragma warning restore CA1062
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [Authorize]
    [HttpPost("email-change/confirm")]
    [RateLimit(Limit = 10, PeriodInMinutes = 15, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> ConfirmChange(EmailOwnershipConfirmation request, CancellationToken ct) =>
        (await ownership.ConfirmEmailChangeAsync(
            Actor,
            Version,
            request.ChallengeId,
            request.Token,
            ct)).ToActionResult(_ => Ok(new { message = "Email updated. Please sign in again." }));
#pragma warning restore CA1062
#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on users.
    [Authorize]
    [HttpGet("sign-in-methods")]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> SignInMethods([FromServices] IUserRepository users, CancellationToken ct)
    {
        var user = await users.GetByIdWithDetailsAsync(Actor, ct);
        return user is null ? Unauthorized() : Ok(new { hasPassword = user.IsEmailVerified && user.PasswordHash is not null });
    }
#pragma warning restore CA1062
}
public sealed record EmailOwnershipRequest(string Email) : IRateLimitSubject
{
    string? IRateLimitSubject.Subject => Email;
}
public sealed record EmailEnrollmentConfirmation(Guid ChallengeId, string Token, string Password, string FirstName, string LastName);
public sealed record EmailOwnershipConfirmation(Guid ChallengeId, string Token);
public sealed record ReauthenticationRequest(string? Password);
public sealed record EmailChangeRequest(string Email, string ReauthProof) : IRateLimitSubject
{
    string? IRateLimitSubject.Subject => Email;
}
