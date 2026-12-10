using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Shops.GstLookup;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Shops.GstLookup;

public class PrepareShopGstLookupHandlerTests
{
    private const string ValidGstin = "29ABCDE1234F1ZW";
    private readonly ShopSetupAccessFixture _setup = new();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IExternalShopGstLookup _provider = Substitute.For<IExternalShopGstLookup>();
    private readonly IShopGstLookupDrafts _drafts = Substitute.For<IShopGstLookupDrafts>();

    private PrepareShopGstLookupHandler CreateSut(IShopLicenceFence? customFence = null)
    {
        var access = customFence is null
            ? _setup.Access
            : new Intelibill.Application.Features.Shops.Setup.ShopSetupAccess(
                _setup.UnitOfWork,
                _setup.Shops,
                _setup.Authority,
                _setup.Sessions,
                _setup.Scope,
                customFence);
        return new(access, _setup.Shops, _users, new(_provider, _drafts, TimeProvider.System));
    }

    private void StubSuccessfulLookup()
    {
        var preview = new ShopGstLookupPreview(ValidGstin, "Legal Name", "Trade Name", "Active", "Regular", null, false);
        _provider.LookupAsync(ValidGstin, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<ExternalShopGstLookup>>(new ExternalShopGstLookup.Found(preview, "IndiaCos", "{}")));
        _drafts.TryStore(Arg.Any<Guid>(), Arg.Any<ShopGstLookupDraft>()).Returns(true);
    }

    [Fact]
    public async Task HandleAsync_AdditionalShopForAuthorizedOwner_StoresSourceShopScopeOnDraft()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var sourceShopId = Guid.NewGuid();
        var session = _setup.Member(sourceShopId, user, ShopRole.Owner);
        _users.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        StubSuccessfulLookup();

        var result = await CreateSut().HandleAsync(new(ValidGstin, session), CancellationToken.None);

        Assert.False(result.IsError);
        _drafts.Received(1).TryStore(
            Arg.Any<Guid>(),
            Arg.Is<ShopGstLookupDraft>(draft => draft.SourceShopId == sourceShopId && draft.PartyScope == null));
    }

    [Fact]
    public async Task HandleAsync_AdditionalShopWhenSourceLicenceIsDenied_RefusesBeforeCallingProvider()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var sourceShopId = Guid.NewGuid();
        var session = _setup.Member(sourceShopId, user, ShopRole.Owner);
        var fence = Substitute.For<IShopLicenceFence>();
        var decision = new LicenceDecision(LicenceOutcome.Blocked, true, Errors.Licence.PendingActivation);
        fence.EnterAsync(sourceShopId, LicenceAction.OperationalCapacity, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<ShopLicenceLease>>(new ShopLicenceLease(sourceShopId, null, null, null, decision)));

        var result = await CreateSut(fence).HandleAsync(new(ValidGstin, session), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Licence.PendingActivation.Code, result.FirstError.Code);
        await _provider.DidNotReceive().LookupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_AdditionalShopWhenEnforcedNonOwner_RefusesBeforeCallingProvider()
    {
        var user = User.CreateWithEmail("manager@test.com", "hash", "Manager", "One");
        var sourceShopId = Guid.NewGuid();
        var session = _setup.Member(sourceShopId, user, ShopRole.Manager);
        var fence = Substitute.For<IShopLicenceFence>();
        var decision = new LicenceDecision(LicenceOutcome.Allowed, true);
        fence.EnterAsync(sourceShopId, LicenceAction.OperationalCapacity, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<ShopLicenceLease>>(new ShopLicenceLease(sourceShopId, null, null, null, decision)));

        var result = await CreateSut(fence).HandleAsync(new(ValidGstin, session), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.UserIsNotOwner.Code, result.FirstError.Code);
        await _provider.DidNotReceive().LookupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
