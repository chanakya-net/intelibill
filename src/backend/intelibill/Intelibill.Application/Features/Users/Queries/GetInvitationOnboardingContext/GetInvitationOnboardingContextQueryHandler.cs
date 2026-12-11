using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Users.Queries.GetInvitationOnboardingContext;

public sealed class GetInvitationOnboardingContextQueryHandler(
    IMembershipAuthorityRepository authority,
    TimeProvider clock)
{
    private const int MaxTokenLength = 100;

#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.Authentication)]
    public async Task<ErrorOr<InvitationOnboardingContextDto>> HandleAsync(
        GetInvitationOnboardingContextQuery query,
        CancellationToken cancellationToken)
    {
        if (query.InvitationId == Guid.Empty
            || string.IsNullOrWhiteSpace(query.Token)
            || query.Token.Length > MaxTokenLength)
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        var now = clock.GetUtcNow();
        var offer = await authority.PeekInvitationAsync(query.InvitationId, cancellationToken);
        if (offer is null || !offer.IsPending(now) || !InvitationTokens.Matches(offer.TokenHash, query.Token))
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        var inviter = await authority.FindMembershipAsync(offer.ShopId, offer.InvitedByUserId, cancellationToken);
        if (inviter is null
            || !inviter.IsActive
            || inviter.Role != ShopRole.Owner
            || inviter.AuthorityVersion != offer.InviterAuthorityVersion)
        {
            return Errors.Users.InvitationOnboardingUnavailable;
        }

        if (await authority.FindUserByEmailAsync(offer.Email, cancellationToken) is not null)
        {
            return new InvitationOnboardingContextDto(InvitationOnboardingAction.SignIn);
        }

        if (offer.PendingUserId is { } pendingUserId)
        {
            var pendingUser = await authority.FindUserAsync(pendingUserId, cancellationToken);
            if (pendingUser is { IsPendingInvitation: true }
                && string.Equals(pendingUser.PendingInvitationEmail, offer.Email, StringComparison.Ordinal))
            {
                return new InvitationOnboardingContextDto(InvitationOnboardingAction.SetPassword);
            }
        }

        return new InvitationOnboardingContextDto(InvitationOnboardingAction.SignIn);
    }
#pragma warning restore CA1062
}
