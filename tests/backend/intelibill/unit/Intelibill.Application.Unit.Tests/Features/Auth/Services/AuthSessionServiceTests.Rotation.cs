using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Auth.DTOs;
using Intelibill.Application.Features.Auth.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Intelibill.Application.Unit.Tests.Features.Auth.Services;

public partial class AuthSessionServiceTests
{
    [Fact]
    public async Task RotateAsync_AtExactExpiry_IsRefused()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id);
        var held = GivenRefreshCredential(user, session.Id, expiresAt: Now);

        var result = await Service().RotateAsync("held", null, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.InvalidRefreshToken.Code, result.FirstError.Code);
        Assert.Null(held.ConsumedAt);
        await _refreshTokens.DidNotReceive().AddAsync(Arg.Any<RefreshToken>(), Arg.Any<CancellationToken>());
        await _sessions.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RotateAsync_RevokedCredential_IsRefusedWithoutEndingAnything()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id);
        var held = GivenRefreshCredential(user, session.Id);
        held.Revoke("signed-out", Now.AddMinutes(-1));

        var result = await Service().RotateAsync("held", null, CancellationToken.None);

        Assert.True(result.IsError);
        await _sessions.DidNotReceive().RevokeAsync(
            Arg.Any<AuthSession>(),
            Arg.Any<string>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>());
        await _sessions.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The access token is signed inside the transaction. If signing fails nothing commits, so the
    /// presented credential is still the live one and no successor exists to be orphaned.
    /// </summary>
    [Fact]
    public async Task RotateAsync_WhenSigningFails_DoesNotCommit()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id);
        GivenRefreshCredential(user, session.Id);
        var service = Service();
        _tokens.GenerateAccessTokenAsync(Arg.Any<User>(), Arg.Any<AuthSession>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Signing key unavailable."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RotateAsync("held", null, CancellationToken.None));

        await _sessions.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RotateAsync_WhenTheSessionWasRevoked_RefusesTheCredential()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id);
        session.Revoke("user-revoked", Now);
        GivenRefreshCredential(user, session.Id);

        var result = await Service().RotateAsync("held", null, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.InvalidRefreshToken.Code, result.FirstError.Code);
    }

    /// <summary>
    /// A database restored from before an epoch change hands back the sessions it held. They name
    /// the old epoch, so they are refused and the people holding them authenticate again.
    /// </summary>
    [Fact]
    public async Task RotateAsync_WhenTheSessionNamesAnOlderRecoveryEpoch_RefusesTheCredential()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id, epoch: "0");
        GivenRefreshCredential(user, session.Id);

        var result = await Service().RotateAsync("held", null, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.InvalidRefreshToken.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task RotateAsync_WhenTheAccountMovedToANewSecurityVersion_RefusesTheCredential()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user, Authority(user, securityVersion: user.SecurityVersion + 1));
        var session = LiveSession(user, shop.Id);
        GivenRefreshCredential(user, session.Id);

        var result = await Service().RotateAsync("held", null, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.InvalidRefreshToken.Code, result.FirstError.Code);
    }

    // ── Signing out ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task SignOutAsync_EndsTheSessionTheCredentialBelongsTo()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id);
        var held = GivenRefreshCredential(user, session.Id);

        var result = await Service().SignOutAsync("held", CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _ = _sessions.LockUserAuthorityAsync(user.Id, Arg.Any<CancellationToken>());
            _ = _sessions.LockAsync(user.Id, session.Id, Arg.Any<CancellationToken>());
            _ = _refreshTokens.LockAsync(held.Id, Arg.Any<CancellationToken>());
            _ = _sessions.RevokeAsync(session, "signed-out", Now, Arg.Any<CancellationToken>());
            _ = _sessions.CommitAsync(Arg.Any<CancellationToken>());
        });
    }

    /// <summary>
    /// Signing out with a credential that was already exchanged is the same signal as renewing with
    /// one, and gets the same answer: the session ends as a replay, and the caller is refused.
    /// </summary>
    [Fact]
    public async Task SignOutAsync_WithAConsumedCredential_EndsTheSessionAsAReplay()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id);
        var held = GivenRefreshCredential(user, session.Id);
        held.Rotate(RefreshTokenSecrets.Hash("successor"), Now.AddDays(7), Now.AddMinutes(-1));

        var result = await Service().SignOutAsync("held", CancellationToken.None);

        Assert.True(result.IsError);
        await _sessions.Received(1).RevokeAsync(session, "refresh-reuse", Now, Arg.Any<CancellationToken>());
        await _sessions.Received(1).CommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SignOutAsync_UnknownCredential_RevokesNothing()
    {
        _refreshTokens.FindOwnerByHashAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((RefreshTokenOwner?)null);

        var result = await Service().SignOutAsync("never-issued", CancellationToken.None);

        Assert.True(result.IsError);
        await _sessions.DidNotReceive().RevokeAsync(
            Arg.Any<AuthSession>(),
            Arg.Any<string>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>());
        await _sessions.DidNotReceive().CommitAsync(Arg.Any<CancellationToken>());
    }

    // ── Rescoping one device ─────────────────────────────────────────────────────

    [Fact]
    public async Task RescopeAsync_WhenTheCallerIsAnActiveMember_MovesThatSessionsScope()
    {
        var user = VerifiedOwner(out var shop, ShopRole.Manager);
        AccountIs(user);
        var session = LiveSession(user, activeShopId: null);

        var result = await Service().RescopeAsync(user.Id, session.Id, shop.Id, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(shop.Id, result.Value.ActiveShopId);
        Assert.Equal(shop.Id, session.ActiveShopId);
        Assert.Equal(1, result.Value.ScopeVersion);
    }

    [Fact]
    public async Task RescopeAsync_WhenTheCallerHasNoMembershipInTheShop_IsRefused()
    {
        var user = VerifiedOwner(out _);
        AccountIs(user);
        var session = LiveSession(user, activeShopId: null);

        var result = await Service().RescopeAsync(user.Id, session.Id, Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task RescopeAsync_WhenTheMembershipIsSuspended_IsRefused()
    {
        var user = VerifiedOwner(out var shop, ShopRole.Manager, MembershipStatus.Suspended);
        AccountIs(user);
        var session = LiveSession(user, activeShopId: null);

        var result = await Service().RescopeAsync(user.Id, session.Id, shop.Id, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
    }

    /// <summary>
    /// Rescoping reuses the session it was asked for and creates nothing, so choosing a shop can
    /// never hand out a credential a sign-in did not earn.
    /// </summary>
    [Fact]
    public async Task RescopeAsync_CreatesNoSessionAndNoRefreshCredential()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, activeShopId: null);

        _ = await Service().RescopeAsync(user.Id, session.Id, shop.Id, CancellationToken.None);

        await _sessions.DidNotReceive().AddAsync(Arg.Any<AuthSession>(), Arg.Any<CancellationToken>());
        await _refreshTokens.DidNotReceive().AddAsync(Arg.Any<RefreshToken>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RescopeAsync_WhenTheSessionBelongsToAnotherAccount_IsRefused()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        _sessions.FindAsync(user.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((AuthSession?)null);

        var result = await Service().RescopeAsync(user.Id, Guid.NewGuid(), shop.Id, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.SessionInvalidated.Code, result.FirstError.Code);
    }

    // ── Listing and revoking ─────────────────────────────────────────────────────

    [Fact]
    public async Task ListAsync_MarksTheRequestingDeviceAndHidesEndedOnes()
    {
        var user = VerifiedOwner(out var shop);
        var current = AuthSession.Start(
            user.Id,
            1,
            Epoch,
            shop.Id,
            new DeviceMetadata("Counter tablet", "203.0.113.4"),
            Now,
            Now.AddDays(7));
        var other = AuthSession.Start(user.Id, 1, Epoch, null, DeviceMetadata.Unknown, Now.AddMinutes(-5), Now.AddDays(7));
        var ended = AuthSession.Start(user.Id, 1, Epoch, null, DeviceMetadata.Unknown, Now, Now.AddDays(7));
        ended.Revoke("user-revoked", Now);
        _sessions.ListAsync(user.Id, Arg.Any<CancellationToken>()).Returns([current, other, ended]);

        var result = await Service().ListAsync(user.Id, current.Id, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2, result.Value.Count);
        Assert.Equal(current.Id, result.Value[0].SessionId);
        Assert.True(result.Value[0].IsCurrent);
        Assert.Equal("Counter tablet", result.Value[0].UserAgent);
        Assert.False(result.Value[1].IsCurrent);
    }

    /// <summary>
    /// Another account's session is reported missing rather than refused: saying "not yours" would
    /// confirm that the id exists.
    /// </summary>
    [Fact]
    public async Task RevokeAsync_WhenTheSessionBelongsToAnotherAccount_ReportsItMissing()
    {
        var user = VerifiedOwner(out _);
        AccountIs(user);
        _sessions.LockAsync(user.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((AuthSession?)null);

        var result = await Service().RevokeAsync(user.Id, Guid.NewGuid(), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.SessionNotFound.Code, result.FirstError.Code);
        await _sessions.DidNotReceive().RevokeAsync(
            Arg.Any<AuthSession>(),
            Arg.Any<string>(),
            Arg.Any<DateTimeOffset>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RevokeAsync_EndsTheNamedDeviceUnderTheAccountLock()
    {
        var user = VerifiedOwner(out var shop);
        AccountIs(user);
        var session = LiveSession(user, shop.Id);

        var result = await Service().RevokeAsync(user.Id, session.Id, CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _ = _sessions.LockUserAuthorityAsync(user.Id, Arg.Any<CancellationToken>());
            _ = _sessions.LockAsync(user.Id, session.Id, Arg.Any<CancellationToken>());
            _ = _sessions.RevokeAsync(session, "user-revoked", Now, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task RevokeAllAsync_SparesNoDeviceIncludingTheCaller()
    {
        var user = VerifiedOwner(out _);
        AccountIs(user);

        var result = await Service().RevokeAllAsync(user.Id, CancellationToken.None);

        Assert.False(result.IsError);
        await _sessions.Received(1).RevokeAllAsync(user.Id, null, "user-revoked-all", Now, Arg.Any<CancellationToken>());
    }

    private RefreshToken GivenRefreshCredential(User user, Guid sessionId, DateTimeOffset? expiresAt = null)
    {
        var held = RefreshToken.Issue(
            user.Id,
            sessionId,
            user.SecurityVersion,
            RefreshTokenSecrets.Hash("held"),
            expiresAt ?? Now.AddDays(7));
        _refreshTokens.FindOwnerByHashAsync(RefreshTokenSecrets.Hash("held"), Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenOwner(held.Id, user.Id, sessionId));
        _refreshTokens.LockAsync(held.Id, Arg.Any<CancellationToken>()).Returns(held);
        return held;
    }

    /// <summary>
    /// A stub rather than a substitute: a ValueTask-returning member must be consumed once, which a
    /// configured substitute cannot promise across the several calls one operation makes.
    /// </summary>
    private sealed class FixedEpoch(string epoch) : IRecoveryEpochProvider
    {
        public ValueTask<string> GetCurrentAsync(CancellationToken ct = default) => ValueTask.FromResult(epoch);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
