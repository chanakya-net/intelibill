using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Shops.Commands.CreateShop;
using Intelibill.Application.Features.Shops.GstLookup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Shops.Commands.CreateShop;

public class CreateShopCommandHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly ShopSetupAccessFixture _setup = new();
    private IShopRepository _shopRepository => _setup.Shops;
    private readonly ISupplierRepository _supplierRepository = Substitute.For<ISupplierRepository>();
    private readonly IAuthSessionService _sessions = Substitute.For<IAuthSessionService>();
    private readonly ITenantWriteScope _tenantWriteScope = Substitute.For<ITenantWriteScope>();
    private readonly IShopGstLookupDrafts _gstLookups = Substitute.For<IShopGstLookupDrafts>();
    private IUnitOfWork _unitOfWork => _setup.UnitOfWork;

    private CreateShopCommandHandler Handler() => new(
        _userRepository,
        _shopRepository,
        _sessions,
        _tenantWriteScope,
        _unitOfWork,
        TimeProvider.System,
        new NewShopDefaults(
            _supplierRepository,
            Substitute.For<IExpiryPolicyRepository>(),
            Substitute.For<IShopSetupPreferencesRepository>()),
        _setup.Access,
        _gstLookups);

    [Fact]
    public async Task HandleAsync_FirstShop_AssignsDefaultAndMovesTheRequestingSessionIntoIt()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var sessionId = Guid.NewGuid();
        var command = new CreateShopCommand(
            user.Id,
            sessionId,
            "Main Shop",
            "42 MG Road",
            "Bengaluru",
            "Karnataka",
            "560001",
            "Chandra",
            "9876543210",
            "27AAPFU0939F1ZV");

        _userRepository.GetByIdWithDetailsAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _sessions.RescopeAsync(user.Id, sessionId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => AuthResults.Scope(call.ArgAt<Guid>(2)));

        var result = await Handler().HandleAsync(
            command with { Session = _setup.Session(command.UserId, sessionId: command.SessionId) },
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(result.Value.ActiveShopId);
        Assert.True(user.ShopMemberships.Single().IsDefault);

        await _shopRepository.Received(1).AddAsync(
            Arg.Is<Shop>(s =>
                s.Name == "Main Shop"
                && s.Address == "42 MG Road"
                && s.City == "Bengaluru"
                && s.State == "Karnataka"
                && s.Pincode == "560001"
                && s.ContactPerson == "Chandra"
                && s.MobileNumber == "9876543210"
                && s.GstNumber == "27AAPFU0939F1ZV"),
            Arg.Any<CancellationToken>());

        await _shopRepository.Received(1).PublishRegistrationAsync(
            Arg.Is<Shop>(shop => shop.Id == result.Value.ActiveShopId), Arg.Any<CancellationToken>());

        await _supplierRepository.Received(1).AddAsync(Arg.Is<Supplier>(s => s.IsSystem), Arg.Any<CancellationToken>());

        // The shop is committed before the scope moves, so the caller never loses a created shop to
        // a failed rescope.
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _sessions.Received(1).RescopeAsync(
            user.Id,
            sessionId,
            Arg.Is<Guid>(id => id == user.ShopMemberships.Single().ShopId),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Creating a shop must not hand out a new refresh credential: the device that asked keeps the
    /// one its sign-in earned.
    /// </summary>
    [Fact]
    public async Task HandleAsync_ReturnsAnAccessScopeWithNoRefreshCredential()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        _userRepository.GetByIdWithDetailsAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _sessions.RescopeAsync(user.Id, Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => AuthResults.Scope(call.ArgAt<Guid>(2)));

        var session = _setup.Session(user.Id);
        var result = await Handler().HandleAsync(
            new CreateShopCommand(user.Id, session.SessionId, "Main", "A", "C", "S", "560001", null, null, null) { Session = session },
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.IsType<Application.Features.Auth.DTOs.AccessScopeResult>(result.Value);
        await _sessions.DidNotReceive().StartAsync(
            Arg.Any<Application.Features.Auth.DTOs.AuthenticationProof>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// MemberSeatCapacity: shop creation seats only its initial Owner. It is the bootstrap seat of a shop that
    /// has no licence projection yet, so it is never counted against a member allowance.
    /// </summary>
    [Fact]
    public async Task HandleAsync_SeatsExactlyOneActiveOwner()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        _userRepository.GetByIdWithDetailsAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _sessions.RescopeAsync(user.Id, Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => AuthResults.Scope(call.ArgAt<Guid>(2)));

        var session = _setup.Session(user.Id);
        var result = await Handler().HandleAsync(
            new CreateShopCommand(user.Id, session.SessionId, "Main", "A", "C", "S", "560001", null, null, null) { Session = session },
            CancellationToken.None);

        Assert.False(result.IsError);
        var seat = Assert.Single(user.ShopMemberships);
        Assert.Equal(Domain.Enums.ShopRole.Owner, seat.Role);
        Assert.Equal(Domain.Enums.MembershipStatus.Active, seat.Status);
        Assert.Equal(result.Value.ActiveShopId, seat.ShopId);
    }

    [Fact]
    public async Task HandleAsync_AdditionalShopWithMatchingLookup_ConsumesDraftAndCreatesShop()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var sourceShopId = Guid.NewGuid();
        var session = _setup.Member(sourceShopId, user, Domain.Enums.ShopRole.Owner);
        var lookupId = Guid.NewGuid();
        _userRepository.GetByIdWithDetailsAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _sessions.RescopeAsync(user.Id, session.SessionId, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => AuthResults.Scope(call.ArgAt<Guid>(2)));
        _gstLookups.Find(lookupId, user.Id, session.SessionId).Returns(
            new ShopGstLookupDraft(user.Id, session.SessionId, "27AAPFU0939F1ZV", "IndiaCos", DateTimeOffset.UtcNow, "{}")
            {
                SourceShopId = sourceShopId,
            });

        var command = new CreateShopCommand(
            user.Id,
            session.SessionId,
            "Second Shop",
            "42 MG Road",
            "Pune",
            "Maharashtra",
            "411001",
            null,
            null,
            "27AAPFU0939F1ZV")
        {
            Session = session,
            GstLookupId = lookupId,
        };

        var result = await Handler().HandleAsync(command, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotEqual(sourceShopId, result.Value.ActiveShopId);
        _gstLookups.Received(1).Remove(lookupId);
    }

    [Fact]
    public async Task HandleAsync_AdditionalShopWithLookupFromAnotherScope_ReturnsGstLookupExpired()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var sourceShopId = Guid.NewGuid();
        var session = _setup.Member(sourceShopId, user, Domain.Enums.ShopRole.Owner);
        var lookupId = Guid.NewGuid();
        _userRepository.GetByIdWithDetailsAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _gstLookups.Find(lookupId, user.Id, session.SessionId).Returns(
            new ShopGstLookupDraft(user.Id, session.SessionId, "27AAPFU0939F1ZV", "IndiaCos", DateTimeOffset.UtcNow, "{}")
            {
                SourceShopId = null,
            });

        var command = new CreateShopCommand(
            user.Id,
            session.SessionId,
            "Second Shop",
            "42 MG Road",
            "Pune",
            "Maharashtra",
            "411001",
            null,
            null,
            "27AAPFU0939F1ZV")
        {
            Session = session,
            GstLookupId = lookupId,
        };

        var result = await Handler().HandleAsync(command, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Shop.GstLookupExpired", result.FirstError.Code);
        _gstLookups.DidNotReceive().Remove(lookupId);
    }
}
