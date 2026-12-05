using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Expiry;
using Intelibill.Application.Features.Tills;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Common.Licensing.Offline;

public sealed class OfflineLicencePermitIssuerTests
{
    private static readonly byte[] PublicKey = [1, 2, 3];

    private readonly IShopLicenceFence _fence = Substitute.For<IShopLicenceFence>();
    private readonly ILiveSessionAuthority _authority = Substitute.For<ILiveSessionAuthority>();
    private readonly IMembershipAuthorityRepository _actors = Substitute.For<IMembershipAuthorityRepository>();
    private readonly IOfflineLicenceEvidenceStore _store = Substitute.For<IOfflineLicenceEvidenceStore>();
    private readonly IOfflinePermitSigner _signer = Substitute.For<IOfflinePermitSigner>();
    private readonly IOfflineSalesSnapshotStreamingService _streaming = Substitute.For<IOfflineSalesSnapshotStreamingService>();
    private readonly OfflineSnapshotCaptureRegistry _captures = new();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();

    private OfflineLicencePermitIssuer CreateSut(TimeProvider clock)
    {
        var gates = new OfflinePermitGates(
            Substitute.For<IExpiryPolicyFence>(),
            Substitute.For<ITillRepository>(),
            Substitute.For<ITillSessionPolicy>(),
            Substitute.For<IBusinessClock>());

        return new OfflineLicencePermitIssuer(
            _fence,
            _authority,
            _actors,
            gates,
            _store,
            _signer,
            _streaming,
            _captures,
            _unitOfWork,
            clock);
    }

    private (SessionClaims Session, InvoiceLease Lease) ArrangeCapture(DateTimeOffset reservedAt)
    {
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var session = new SessionClaims(userId, sessionId, 1, 1, shopId, "Owner");
        var lease = InvoiceLease.Create(
            shopId,
            Guid.NewGuid(),
            "pos-1",
            2026,
            "A/2627/",
            1,
            200,
            6,
            reservedAt,
            reservedAt.AddDays(7),
            userId,
            sessionId);
        var licence = new ShopLicenceLease(
            shopId,
            Guid.NewGuid(),
            1,
            1,
            new LicenceDecision(
                LicenceOutcome.Allowed,
                Enforced: true,
                AuthorityVerifiedAt: reservedAt.AddHours(-1),
                ValidUntil: reservedAt.AddHours(47)))
        {
            AffiliationRequestId = Guid.NewGuid(),
            AccountEvidenceId = Guid.NewGuid(),
            ShopEvidenceId = Guid.NewGuid(),
        };

        _store.IsBeingReserved(lease).Returns(true);
        _fence.EnterAsync(shopId, LicenceAction.NewTrading, Arg.Any<CancellationToken>()).Returns(licence);
        _actors.TryLockUserAsync(userId, true, Arg.Any<CancellationToken>()).Returns(RowLockOutcome.Acquired);
        _authority.IsValidAsync(session, Arg.Any<CancellationToken>()).Returns(true);
        _store.ReadAuthAsync(shopId, userId, sessionId, reservedAt, Arg.Any<CancellationToken>())
            .Returns(new OfflineAuthFacts(1, 1, reservedAt.AddHours(12)));
        _signer.SignAsync(OfflinePermitContractV1.GrantType, Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(new OfflinePermitSignature("key-1", PublicKey, "hdr.payload.sig"));
        _store.ExecuteInSavepointAsync(
                Arg.Any<string>(),
                Arg.Any<Func<Task<ErrorOr<Success>>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Func<Task<ErrorOr<Success>>>>(1)());
        _store.RetainKeyAsync(shopId, "key-1", PublicKey, reservedAt, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<Success>>(Result.Success));

        return (session, lease);
    }

    [Fact]
    public async Task Capture_UsesTheReservationInstant_NotASecondClockRead()
    {
        var reservedAt = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        var issuerClock = new FixedClock(reservedAt.AddMinutes(-1));
        var (session, lease) = ArrangeCapture(reservedAt);

        OfflineLicenseGrant? staged = null;
        _store.StageGrant(Arg.Do<OfflineLicenseGrant>(row => staged = row));

        var result = await CreateSut(issuerClock).CaptureGrantAsync(session, lease, reservedAt, CancellationToken.None);

        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        Assert.Equal("key-1", result.Value.KeyId);
        Assert.Equal("hdr.payload.sig", result.Value.SignedGrant);
        Assert.NotNull(staged);
        Assert.Equal(reservedAt, staged.DeviceVerifiedAt);
        Assert.Equal(reservedAt, staged.CapturedAt);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
