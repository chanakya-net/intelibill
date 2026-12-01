using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Users;
using Intelibill.Application.Features.Users.Commands.CompleteInvitationOnboarding;
using Intelibill.Application.Features.Users.Queries.GetInvitationOnboardingContext;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Users;

public sealed class InvitationOnboardingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void Validator_RejectsInvalidIdsTokensAndPasswords()
    {
        var validator = new CompleteInvitationOnboardingCommandValidator();

        Assert.False(validator.Validate(new CompleteInvitationOnboardingCommand(Guid.Empty, "tok", "Pass123!Aa")).IsValid);
        Assert.False(validator.Validate(new CompleteInvitationOnboardingCommand(Guid.NewGuid(), "", "Pass123!Aa")).IsValid);
        Assert.False(validator.Validate(new CompleteInvitationOnboardingCommand(Guid.NewGuid(), "tok", "short")).IsValid);
        Assert.False(validator.Validate(
            new CompleteInvitationOnboardingCommand(Guid.NewGuid(), "tok", new string('a', 129))).IsValid);
        Assert.True(validator.Validate(new CompleteInvitationOnboardingCommand(Guid.NewGuid(), "tok", "Pass123!Aa")).IsValid);
    }

    [Fact]
    public async Task ContextQuery_ReturnsSetPassword_ForBoundPendingUser()
    {
        var authority = Substitute.For<IMembershipAuthorityRepository>();
        var shopId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();
        var pending = User.CreatePendingForInvitation("new@example.com");
        var token = InvitationTokens.New();
        var invitation = ShopInvitation.Create(
            shopId, "new@example.com", ShopRole.Staff, InvitationTokens.Hash(token), inviterId, 0, Now.AddDays(7), pending.Id);
        var inviter = ShopMembership.Create(shopId, inviterId, ShopRole.Owner, isDefault: true);

        authority.PeekInvitationAsync(invitation.Id, Arg.Any<CancellationToken>()).Returns(invitation);
        authority.FindMembershipAsync(shopId, inviterId, Arg.Any<CancellationToken>()).Returns(inviter);
        authority.FindUserByEmailAsync("new@example.com", Arg.Any<CancellationToken>()).Returns((User?)null);
        authority.FindUserAsync(pending.Id, Arg.Any<CancellationToken>()).Returns(pending);

        var handler = new GetInvitationOnboardingContextQueryHandler(authority, new FixedClock(Now));
        var result = await handler.HandleAsync(new GetInvitationOnboardingContextQuery(invitation.Id, token), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(InvitationOnboardingAction.SetPassword, result.Value.Action);
    }

    [Fact]
    public async Task ContextQuery_ReturnsSignIn_WhenExistingAccountOwnsEmail()
    {
        var authority = Substitute.For<IMembershipAuthorityRepository>();
        var shopId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();
        var existing = User.CreateWithEmail("existing@example.com", "hash", "Existing", "User");
        var pending = User.CreatePendingForInvitation("existing@example.com");
        var token = InvitationTokens.New();
        var invitation = ShopInvitation.Create(
            shopId, "existing@example.com", ShopRole.Manager, InvitationTokens.Hash(token), inviterId, 0, Now.AddDays(7), pending.Id);
        var inviter = ShopMembership.Create(shopId, inviterId, ShopRole.Owner, isDefault: true);

        authority.PeekInvitationAsync(invitation.Id, Arg.Any<CancellationToken>()).Returns(invitation);
        authority.FindMembershipAsync(shopId, inviterId, Arg.Any<CancellationToken>()).Returns(inviter);
        authority.FindUserByEmailAsync("existing@example.com", Arg.Any<CancellationToken>()).Returns(existing);

        var handler = new GetInvitationOnboardingContextQueryHandler(authority, new FixedClock(Now));
        var result = await handler.HandleAsync(new GetInvitationOnboardingContextQuery(invitation.Id, token), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(InvitationOnboardingAction.SignIn, result.Value.Action);
    }

    [Fact]
    public async Task ContextQuery_ReturnsSignIn_ForLegacyInvitationWithoutPendingUser()
    {
        var authority = Substitute.For<IMembershipAuthorityRepository>();
        var shopId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();
        var token = InvitationTokens.New();
        var invitation = ShopInvitation.Create(
            shopId, "legacy@example.com", ShopRole.Staff, InvitationTokens.Hash(token), inviterId, 0, Now.AddDays(7), pendingUserId: null);
        var inviter = ShopMembership.Create(shopId, inviterId, ShopRole.Owner, isDefault: true);

        authority.PeekInvitationAsync(invitation.Id, Arg.Any<CancellationToken>()).Returns(invitation);
        authority.FindMembershipAsync(shopId, inviterId, Arg.Any<CancellationToken>()).Returns(inviter);
        authority.FindUserByEmailAsync("legacy@example.com", Arg.Any<CancellationToken>()).Returns((User?)null);

        var handler = new GetInvitationOnboardingContextQueryHandler(authority, new FixedClock(Now));
        var result = await handler.HandleAsync(new GetInvitationOnboardingContextQuery(invitation.Id, token), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(InvitationOnboardingAction.SignIn, result.Value.Action);
    }

    [Fact]
    public async Task ContextQuery_ReturnsGenericUnavailable_WhenProofOrInviterIsInvalid()
    {
        var authority = Substitute.For<IMembershipAuthorityRepository>();
        var shopId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();
        var token = InvitationTokens.New();
        var invitation = ShopInvitation.Create(
            shopId, "member@example.com", ShopRole.Staff, InvitationTokens.Hash(token), inviterId, 0, Now.AddDays(7));
        var demotedInviter = ShopMembership.Create(shopId, inviterId, ShopRole.Owner, isDefault: true);
        demotedInviter.ChangeAuthority(ShopRole.Manager, MembershipStatus.Active);

        authority.PeekInvitationAsync(invitation.Id, Arg.Any<CancellationToken>()).Returns(invitation);
        authority.FindMembershipAsync(shopId, inviterId, Arg.Any<CancellationToken>()).Returns(demotedInviter);

        var handler = new GetInvitationOnboardingContextQueryHandler(authority, new FixedClock(Now));

        var wrongToken = await handler.HandleAsync(
            new GetInvitationOnboardingContextQuery(invitation.Id, "wrong-token"), CancellationToken.None);
        var demoted = await handler.HandleAsync(
            new GetInvitationOnboardingContextQuery(invitation.Id, token), CancellationToken.None);

        Assert.True(wrongToken.IsError);
        Assert.Equal(Errors.Users.InvitationOnboardingUnavailable.Code, wrongToken.FirstError.Code);
        Assert.True(demoted.IsError);
        Assert.Equal(Errors.Users.InvitationOnboardingUnavailable.Code, demoted.FirstError.Code);
    }
}
