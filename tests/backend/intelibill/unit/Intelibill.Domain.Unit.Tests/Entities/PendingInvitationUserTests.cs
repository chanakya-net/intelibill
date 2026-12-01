using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Unit.Tests.Entities;

public class PendingInvitationUserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreatePendingForInvitation_CreatesDisabledCredentialFreePlaceholderWithoutDomainEvents()
    {
        var user = User.CreatePendingForInvitation("  NEW.Member@Example.COM ");

        Assert.True(user.IsPendingInvitation);
        Assert.Equal("new.member@example.com", user.PendingInvitationEmail);
        Assert.Null(user.Email);
        Assert.False(user.IsEmailVerified);
        Assert.Null(user.PhoneNumber);
        Assert.False(user.IsPhoneVerified);
        Assert.Null(user.PasswordHash);
        Assert.False(user.IsLoginEnabled);
        Assert.False(user.RequiresOperatorRecovery);
        Assert.Empty(user.ShopMemberships);
        Assert.Empty(user.DomainEvents);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CreatePendingForInvitation_RejectsBlankEmail(string email)
    {
        Assert.Throws<ArgumentException>(() => User.CreatePendingForInvitation(email));
    }

    [Fact]
    public void PendingPlaceholder_BlocksOrdinaryAccountMutationsUntilActivated()
    {
        var pending = User.CreatePendingForInvitation("pending@example.com");
        var membership = ShopMembership.Create(Guid.NewGuid(), pending.Id, ShopRole.Staff, isDefault: true);

        Assert.Throws<InvalidOperationException>(() => pending.UpdatePassword("hash"));
        Assert.Throws<InvalidOperationException>(() => pending.SetLoginEnabled(true));
        Assert.Throws<InvalidOperationException>(() => pending.VerifyEmail("pending@example.com"));
        Assert.Throws<InvalidOperationException>(() => pending.VerifyPhone("+919876543210", Now));
        Assert.Throws<InvalidOperationException>(() => pending.UpdateProfile("pending@example.com", null, "A", "B", "en-IN"));
        Assert.Throws<InvalidOperationException>(() => pending.AddShopMembership(membership));
    }

    [Fact]
    public void ActivateFromInvitation_TransitionsPendingUserAndEmitsRegisteredEvent()
    {
        var pending = User.CreatePendingForInvitation("member@example.com");
        var versionBefore = pending.SecurityVersion;

        pending.ActivateFromInvitation("MEMBER@example.com", "hashed-secret");

        Assert.False(pending.IsPendingInvitation);
        Assert.Null(pending.PendingInvitationEmail);
        Assert.Equal("member@example.com", pending.Email);
        Assert.True(pending.IsEmailVerified);
        Assert.Equal("hashed-secret", pending.PasswordHash);
        Assert.True(pending.IsLoginEnabled);
        Assert.Equal(versionBefore + 1, pending.SecurityVersion);

        var registered = Assert.IsType<UserRegisteredEvent>(Assert.Single(pending.DomainEvents));
        Assert.Equal(pending.Id, registered.UserId);
        Assert.Equal("member@example.com", registered.Email);
    }

    [Fact]
    public void ActivateFromInvitation_RejectsMismatchedEmailOrAlreadyActiveUser()
    {
        var pending = User.CreatePendingForInvitation("member@example.com");

        Assert.Throws<InvalidOperationException>(() =>
            pending.ActivateFromInvitation("other@example.com", "hashed-secret"));
        Assert.Throws<ArgumentException>(() =>
            pending.ActivateFromInvitation("member@example.com", " "));

        pending.ActivateFromInvitation("member@example.com", "hashed-secret");

        Assert.Throws<InvalidOperationException>(() =>
            pending.ActivateFromInvitation("member@example.com", "second-hash"));
    }

    [Fact]
    public void ShopInvitation_BindsAndClearsPendingUserWithoutLosingHistory()
    {
        var shopId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();
        var pendingUserId = Guid.NewGuid();

        var invitation = ShopInvitation.Create(
            shopId,
            "invitee@example.com",
            ShopRole.Manager,
            tokenHash: "hash",
            invitedByUserId: inviterId,
            inviterAuthorityVersion: 2,
            expiresAt: Now.AddDays(7),
            pendingUserId: pendingUserId);

        Assert.Equal(pendingUserId, invitation.PendingUserId);

        invitation.Revoke(Now.AddHours(1));
        invitation.ClearPendingUser();

        Assert.Null(invitation.PendingUserId);
        Assert.Equal("invitee@example.com", invitation.Email);
        Assert.Equal(ShopRole.Manager, invitation.Role);
        Assert.Equal(Now.AddHours(1), invitation.RevokedAt);
    }
}
