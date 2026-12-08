using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Users.Commands.InviteShopMember;
using Intelibill.Application.Features.Users.Commands.RevokeShopInvitation;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Common.Audit;

public sealed class AuditSlice2dMembersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 30, 0, TimeSpan.Zero);

    private static (AuditActionMap Map, AuditEventWriter Writer) CreateAuditPipeline() =>
        (AuditActionMap.CreateFromProviders(new MembersAuditActionMapProvider()), new AuditEventWriter());

    private static IAuditContext CreateContext(AuditActor baseActor)
    {
        var context = Substitute.For<IAuditContext>();
        context.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(call => call.Arg<AuditActor?>() ?? baseActor);
        context.TraceId.Returns("trace-slice-2d");
        return context;
    }

    [Fact]
    public void AllMemberAndInvitationDomainEvents_AreAuditOnlyAndNeverPublishedToWolverine()
    {
        Assert.True(typeof(IAuditOnlyDomainEvent).IsAssignableFrom(typeof(ShopMemberInvitedDomainEvent)));
        Assert.True(typeof(IAuditOnlyDomainEvent).IsAssignableFrom(typeof(ShopInvitationRevokedDomainEvent)));
        Assert.True(typeof(IAuditOnlyDomainEvent).IsAssignableFrom(typeof(ShopInvitationAcceptedDomainEvent)));
        Assert.True(typeof(IAuditOnlyDomainEvent).IsAssignableFrom(typeof(ShopMembershipAuthorityChangedDomainEvent)));
    }

    [Fact]
    public void ShopInvitationCreate_RaisesMemberInvitedEventWithTargetRoleAndZeroPersonalData()
    {
        var (map, writer) = CreateAuditPipeline();
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        const string inviteeEmail = "secret-invitee@example.com";
        const string tokenHash = "SECRET_TOKEN_HASH_VALUE";

        var invitation = ShopInvitation.Create(
            shopId,
            inviteeEmail,
            ShopRole.Manager,
            tokenHash,
            actorId,
            inviterAuthorityVersion: 3,
            expiresAt: Now.AddDays(7),
            pendingUserId: Guid.NewGuid(),
            actorRole: ShopRole.Owner);

        var domainEvent = Assert.Single(invitation.DomainEvents);
        var mapped = Assert.Single(map.Map(domainEvent));

        // Simulate a session active in another shop where the user is only Staff.
        var context = CreateContext(new AuditActor(AuditActorKind.User, actorId, "Staff", null));
        var serialized = writer.Write(mapped.Event, context, Now);

        Assert.Equal(0, serialized.DroppedFieldCount);
        Assert.DoesNotContain(inviteeEmail, serialized.PayloadJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(tokenHash, serialized.PayloadJson, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(serialized.PayloadJson);
        Assert.Equal(shopId.ToString("D"), doc.RootElement.GetProperty("shopId").GetString());
        Assert.Equal(AuditActions.MemberInvited, doc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Access", doc.RootElement.GetProperty("category").GetString());
        Assert.Equal("ShopInvitation", doc.RootElement.GetProperty("entity").GetProperty("type").GetString());
        Assert.Equal(invitation.Id.ToString("D"), doc.RootElement.GetProperty("entity").GetProperty("id").GetString());
        Assert.Equal("User", doc.RootElement.GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal(actorId.ToString("D"), doc.RootElement.GetProperty("actor").GetProperty("userId").GetString());
        Assert.Equal("Owner", doc.RootElement.GetProperty("actor").GetProperty("role").GetString());
        Assert.Equal("Manager", doc.RootElement.GetProperty("summary").GetProperty("invitedRole").GetString());
        Assert.Equal("true", doc.RootElement.GetProperty("summary").GetProperty("provisionsPendingAccount").GetString());
    }

    [Fact]
    public void ShopInvitationRevoke_RaisesInvitationRevokedEventWithLockedActorRoleAndReason()
    {
        var (map, writer) = CreateAuditPipeline();
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var invitation = ShopInvitation.Create(
            shopId,
            "revoke-me@example.com",
            ShopRole.Staff,
            "hash",
            actorId,
            1,
            Now.AddDays(7));
        invitation.ClearDomainEvents();

        invitation.Revoke(Now, actorId, ShopRole.Owner, "Superseded");

        var domainEvent = Assert.Single(invitation.DomainEvents);
        var mapped = Assert.Single(map.Map(domainEvent));
        var context = CreateContext(new AuditActor(AuditActorKind.User, actorId, "Staff", null));
        var serialized = writer.Write(mapped.Event, context, Now);

        Assert.Equal(0, serialized.DroppedFieldCount);
        Assert.DoesNotContain("revoke-me@example.com", serialized.PayloadJson, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(serialized.PayloadJson);
        Assert.Equal(AuditActions.InvitationRevoked, doc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Access", doc.RootElement.GetProperty("category").GetString());
        Assert.Equal("Owner", doc.RootElement.GetProperty("actor").GetProperty("role").GetString());
        Assert.Equal("Superseded", doc.RootElement.GetProperty("summary").GetProperty("reason").GetString());
        Assert.Equal("Staff", doc.RootElement.GetProperty("summary").GetProperty("invitedRole").GetString());
    }

    [Fact]
    public void ShopInvitationAcceptViaOnboarding_UsesInviteeIdAndTargetRoleEvenWithAnonymousContext()
    {
        var (map, writer) = CreateAuditPipeline();
        var shopId = Guid.NewGuid();
        var inviterId = Guid.NewGuid();
        var pendingUserId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var invitation = ShopInvitation.Create(
            shopId,
            "onboard-me@example.com",
            ShopRole.Manager,
            "hash",
            inviterId,
            1,
            Now.AddDays(7),
            pendingUserId);
        invitation.ClearDomainEvents();

        invitation.Accept(
            pendingUserId,
            Now,
            actorRole: ShopRole.Manager,
            membershipId: membershipId,
            viaOnboarding: true,
            reinstated: false);

        var domainEvent = Assert.Single(invitation.DomainEvents);
        var mapped = Assert.Single(map.Map(domainEvent));

        // Anonymous request context: no userId, no role.
        var anonymousContext = CreateContext(new AuditActor(AuditActorKind.User, null, null, null));
        var serialized = writer.Write(mapped.Event, anonymousContext, Now);

        Assert.Equal(0, serialized.DroppedFieldCount);
        Assert.DoesNotContain("onboard-me@example.com", serialized.PayloadJson, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(serialized.PayloadJson);
        Assert.Equal(AuditActions.InvitationAccepted, doc.RootElement.GetProperty("action").GetString());
        Assert.Equal("Access", doc.RootElement.GetProperty("category").GetString());
        Assert.Equal("User", doc.RootElement.GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal(pendingUserId.ToString("D"), doc.RootElement.GetProperty("actor").GetProperty("userId").GetString());
        Assert.Equal("Manager", doc.RootElement.GetProperty("actor").GetProperty("role").GetString());
        Assert.Equal("true", doc.RootElement.GetProperty("summary").GetProperty("viaOnboarding").GetString());
        Assert.Equal("false", doc.RootElement.GetProperty("summary").GetProperty("reinstated").GetString());
        Assert.Equal(membershipId.ToString("D"), doc.RootElement.GetProperty("summary").GetProperty("membershipId").GetString());
    }

    [Fact]
    public void ShopMembershipAuthorityChanges_MapRoleSuspendReactivateRemoveAndCombinedTransitions()
    {
        var (map, writer) = CreateAuditPipeline();
        var shopId = Guid.NewGuid();
        var memberId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var membership = ShopMembership.Create(shopId, memberId, ShopRole.Staff, isDefault: false);
        var context = CreateContext(new AuditActor(AuditActorKind.User, actorId, "Staff", null));

        // 1. No-op emits zero events.
        membership.ChangeAuthority(ShopRole.Staff, MembershipStatus.Active, actorId, ShopRole.Owner);
        Assert.Empty(membership.DomainEvents);

        // 2. Role change only.
        membership.ChangeAuthority(ShopRole.Manager, MembershipStatus.Active, actorId, ShopRole.Owner);
        var roleEvent = Assert.Single(map.Map(Assert.Single(membership.DomainEvents)));
        Assert.Equal(AuditActions.MemberRoleChanged, roleEvent.Event.Action);
        var roleJson = writer.Write(roleEvent.Event, context, Now);
        Assert.Equal(0, roleJson.DroppedFieldCount);
        using (var doc = JsonDocument.Parse(roleJson.PayloadJson))
        {
            Assert.Equal("Owner", doc.RootElement.GetProperty("actor").GetProperty("role").GetString());
            var change = Assert.Single(doc.RootElement.GetProperty("changes").EnumerateArray());
            Assert.Equal("Role", change.GetProperty("field").GetString());
            Assert.Equal("Staff", change.GetProperty("from").GetString());
            Assert.Equal("Manager", change.GetProperty("to").GetString());
        }

        // 3. Suspend only.
        membership.ClearDomainEvents();
        membership.ChangeAuthority(ShopRole.Manager, MembershipStatus.Suspended, actorId, ShopRole.Owner);
        var suspendEvent = Assert.Single(map.Map(Assert.Single(membership.DomainEvents)));
        Assert.Equal(AuditActions.MemberSuspended, suspendEvent.Event.Action);

        // 4. Combined role + reactivate emits both Member.RoleChanged and Member.Reactivated.
        membership.ClearDomainEvents();
        membership.ChangeAuthority(ShopRole.Staff, MembershipStatus.Active, actorId, ShopRole.Owner);
        var combined = map.Map(Assert.Single(membership.DomainEvents));
        Assert.Equal(2, combined.Count);
        Assert.Equal(AuditActions.MemberRoleChanged, combined[0].Event.Action);
        Assert.Equal(AuditActions.MemberReactivated, combined[1].Event.Action);

        // 5. Remove only.
        membership.ClearDomainEvents();
        membership.ChangeAuthority(ShopRole.Staff, MembershipStatus.Removed, actorId, ShopRole.Owner);
        var removeEvent = Assert.Single(map.Map(Assert.Single(membership.DomainEvents)));
        Assert.Equal(AuditActions.MemberRemoved, removeEvent.Event.Action);

        // 6. Reinstate via invitation acceptance does not emit a duplicate admin membership event.
        membership.ClearDomainEvents();
        membership.Reinstate(ShopRole.Manager);
        Assert.Empty(membership.DomainEvents);
    }

    [Fact]
    public async Task InviteShopMemberHandler_EntersTargetTenantWriteScopeAndPassesLockedActorRole()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var authority = Substitute.For<IMembershipAuthorityRepository>();
        var shops = Substitute.For<IShopRepository>();
        var mail = Substitute.For<IIdentityMailOutbox>();
        var onboardingPolicy = Substitute.For<IInvitationOnboardingPolicy>();
        var tenantScope = Substitute.For<ITenantWriteScope>();
        var clock = Substitute.For<TimeProvider>();

        clock.GetUtcNow().Returns(Now);
        mail.Enabled.Returns(true);
        onboardingPolicy.ProvisionPendingUsersEnabled.Returns(false);
        authority.BeginAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IAsyncDisposable>());
        authority.LockShopAsync(shopId, Arg.Any<CancellationToken>()).Returns(true);
        authority.LockMembershipAsync(shopId, actorId, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shopId, actorId, ShopRole.Owner, isDefault: true));
        authority.CountRecentInvitationsAsync(shopId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(0);
        authority.CommitAsync(Arg.Any<CancellationToken>()).Returns(true);
        shops.GetByIdWithMembersAsync(shopId, Arg.Any<CancellationToken>())
            .Returns(Shop.Create("Target Shop", "Addr", "City", "State", "560001", null, null, null));

        ShopInvitation? added = null;
        authority.When(a => a.AddInvitation(Arg.Any<ShopInvitation>()))
            .Do(call => added = call.Arg<ShopInvitation>());

        var sut = new InviteShopMemberCommandHandler(authority, shops, mail, onboardingPolicy, tenantScope, clock);
        var result = await sut.HandleAsync(
            new InviteShopMemberCommand(actorId, shopId, "newmember@example.com", "Manager"),
            CancellationToken.None);

        Assert.False(result.IsError);
        await tenantScope.Received(1).EnterAsync(shopId, Arg.Any<CancellationToken>());
        await authority.Received(1).RevokePendingInvitationsAsync(
            shopId,
            "newmember@example.com",
            Now,
            Arg.Any<CancellationToken>(),
            actorId,
            ShopRole.Owner,
            "Superseded");
        Assert.NotNull(added);
        var invitedEvent = Assert.IsType<ShopMemberInvitedDomainEvent>(Assert.Single(added.DomainEvents));
        Assert.Equal(ShopRole.Owner, invitedEvent.ActorRole);
        Assert.Equal(actorId, invitedEvent.ActorUserId);
    }

    [Fact]
    public async Task RevokeShopInvitationHandler_EntersTargetTenantWriteScopeAndPassesLockedActorRole()
    {
        var shopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var invitation = ShopInvitation.Create(
            shopId,
            "pending@example.com",
            ShopRole.Staff,
            "hash",
            actorId,
            1,
            Now.AddDays(5));
        invitation.ClearDomainEvents();

        var authority = Substitute.For<IMembershipAuthorityRepository>();
        var tenantScope = Substitute.For<ITenantWriteScope>();
        var clock = Substitute.For<TimeProvider>();

        clock.GetUtcNow().Returns(Now);
        authority.BeginAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IAsyncDisposable>());
        authority.LockShopAsync(shopId, Arg.Any<CancellationToken>()).Returns(true);
        authority.LockMembershipAsync(shopId, actorId, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shopId, actorId, ShopRole.Owner, isDefault: true));
        authority.LockInvitationAsync(invitation.Id, Arg.Any<CancellationToken>()).Returns(invitation);
        authority.CommitAsync(Arg.Any<CancellationToken>()).Returns(true);

        var sut = new RevokeShopInvitationCommandHandler(authority, tenantScope, clock);
        var result = await sut.HandleAsync(
            new RevokeShopInvitationCommand(actorId, shopId, invitation.Id),
            CancellationToken.None);

        Assert.False(result.IsError);
        await tenantScope.Received(1).EnterAsync(shopId, Arg.Any<CancellationToken>());
        var revokedEvent = Assert.IsType<ShopInvitationRevokedDomainEvent>(Assert.Single(invitation.DomainEvents));
        Assert.Equal(actorId, revokedEvent.ActorUserId);
        Assert.Equal(ShopRole.Owner, revokedEvent.ActorRole);
        Assert.Equal("Revoked", revokedEvent.Reason);
    }
}
