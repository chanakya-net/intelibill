using Intelibill.Api.Extensions;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Auth.DTOs;
using Intelibill.Application.Features.Users.Commands.AcceptShopInvitation;
using Intelibill.Application.Features.Users.Commands.CompleteInvitationOnboarding;
using Intelibill.Application.Features.Users.DTOs;
using Intelibill.Application.Features.Users.Queries.GetInvitationOnboardingContext;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Intelibill.Api.Controllers;

/// <summary>
/// Acceptance and first-password onboarding live outside <c>/api/shops</c> on purpose: the invited
/// person acts before they have any membership in — or any session scoped to — the inviting shop.
/// </summary>
[ApiController]
[Route("api/invitations")]
[Authorize]
public sealed class InvitationsController : AuthenticatedControllerBase
{
    public InvitationsController(IMessageBus bus) : base(bus)
    {
    }

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [HttpPost("{invitationId:guid}/accept")]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public async Task<IActionResult> AcceptInvitation(
        Guid invitationId,
        [FromBody] AcceptInvitationRequest request,
        CancellationToken cancellationToken)
    {
        var auth = CheckAuth();
        if (auth is not null)
        {
            return auth;
        }

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<MembershipDto>>(
            new AcceptShopInvitationCommand(UserId!.Value, invitationId, request.Token)
            {
                Session = SessionClaims.TryRead(User),
            },
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [AllowAnonymous]
    [HttpPost("{invitationId:guid}/onboarding/context")]
    [RateLimit(Limit = 10, PeriodInMinutes = 15, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<IActionResult> GetOnboardingContext(
        Guid invitationId,
        [FromBody] InvitationOnboardingContextRequest request,
        CancellationToken cancellationToken)
    {
        ApplyNoStoreHeaders();

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<InvitationOnboardingContextDto>>(
            new GetInvitationOnboardingContextQuery(invitationId, request.Token),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // Keep model binding and action checks ahead of any null check on request.
    [AllowAnonymous]
    [HttpPost("{invitationId:guid}/onboarding/complete")]
    [RateLimit(Limit = 10, PeriodInMinutes = 15, BackoffMinutes = 15, FailClosed = true)]
    [LicenceAction(LicenceAction.OperationalCapacity)]
    [SuspensionAtSource]
    public async Task<IActionResult> CompleteOnboarding(
        Guid invitationId,
        [FromBody] CompleteInvitationOnboardingRequest request,
        CancellationToken cancellationToken)
    {
        ApplyNoStoreHeaders();

        var result = await Bus.InvokeAsync<ErrorOr.ErrorOr<AuthResult>>(
            new CompleteInvitationOnboardingCommand(invitationId, request.Token, request.Password),
            cancellationToken);

        return result.ToActionResult(Ok);
    }
#pragma warning restore CA1062

    private void ApplyNoStoreHeaders()
    {
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";
    }
}

public sealed record AcceptInvitationRequest(string Token)
{
    public override string ToString() => nameof(AcceptInvitationRequest);
}

public sealed record InvitationOnboardingContextRequest(string Token)
{
    public override string ToString() => nameof(InvitationOnboardingContextRequest);
}

public sealed record CompleteInvitationOnboardingRequest(string Token, string Password)
{
    public override string ToString() => nameof(CompleteInvitationOnboardingRequest);
}
