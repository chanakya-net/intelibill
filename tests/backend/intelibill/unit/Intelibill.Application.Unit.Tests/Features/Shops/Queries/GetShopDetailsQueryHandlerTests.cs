using ErrorOr;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Periods.Queries.GetGstReturnPeriods;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Application.Features.Shops.Commands.DeclareShopTaxProfile;
using Intelibill.Domain.Policies;
using Intelibill.Application.Features.Shops.Queries.GetShopDetails;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Shops.Queries;

public class GetShopDetailsQueryHandlerTests
{
    private readonly ShopSetupAccessFixture _setup = new();

    private GetShopDetailsQueryHandler Handler() => new(_setup.Access, _setup.Shops, Substitute.For<IBankAccountRepository>());

    [Fact]
    public async Task HandleAsync_WhenUserNotFound_ReturnsError()
    {

        var result = await Handler().HandleAsync(new GetShopDetailsQuery(Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);

        Assert.True(result.IsError);
    }

    [Fact]
    public async Task HandleAsync_WhenMembershipNotFound_ReturnsError()
    {
        var user = User.CreateWithEmail("user@test.com", "pass", "Test", "User");
        var session = _setup.Session(user.Id);

        var result = await Handler().HandleAsync(
            new GetShopDetailsQuery(user.Id, Guid.NewGuid()) { Session = session },
            CancellationToken.None);

        Assert.Equal("Shop.MembershipNotFound", result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenShopNotFound_ReturnsError()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();
        var user = User.CreateWithEmail("user@test.com", "pass", "Test", "User");
        var membership = ShopMembership.Create(shopId, userId, ShopRole.Owner, false);
        user.AddShopMembership(membership);

        _setup.Shops.GetActiveRoleAsync(userId, shopId, Arg.Any<CancellationToken>()).Returns(ShopRole.Owner);
        var session = _setup.Session(userId, shopId);

        var result = await Handler().HandleAsync(new GetShopDetailsQuery(userId, shopId) { Session = session }, CancellationToken.None);

        Assert.Equal("Shop.ShopNotFound", result.FirstError.Code);
    }
    [Theory]
    [InlineData(TaxRegime.Regular, "29AAPFU0939F1ZR", true)]
    [InlineData(TaxRegime.Regular, null, false)]
    [InlineData(TaxRegime.Regular, "bad", false)]
    [InlineData(TaxRegime.Regular, "29AAPFU0939F1Z0", false)]
    [InlineData(TaxRegime.Composition, "29AAPFU0939F1ZR", false)]
    [InlineData(TaxRegime.Unregistered, null, false)]
    [InlineData(TaxRegime.NotDeclared, null, false)]
    public async Task DetailsAndOverviewAgreeOnSavedRegistration(TaxRegime regime, string? gstin, bool expected)
    {
        var owner = User.CreateWithEmail("gst@example.test", "hash", "GST", "Owner");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, gstin);
        // Model historical rows that predate current tax-profile validation.
        typeof(Shop).GetProperty(nameof(Shop.TaxRegime))!.SetValue(shop, regime);
        var session = _setup.Member(shop.Id, owner, ShopRole.Owner, shop);
        var details = await Handler().HandleAsync(new GetShopDetailsQuery(owner.Id, shop.Id) { Session = session },
            CancellationToken.None);
        Assert.False(details.IsError);
        Assert.Equal(expected, details.Value.CanUseGstReturns);

        var filing = Substitute.For<IGstFilingProfileReader>();
        filing.HistoryAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(new GstFilingProfileHistory([]));
        var clock = Substitute.For<IBusinessClock>();
        clock.Today(Arg.Any<string>()).Returns(new DateOnly(2026, 6, 1));
        var overview = new GetGstReturnPeriodsQueryHandler(_setup.Shops, filing,
            Substitute.For<IGstReturnPeriodRepository>(), clock);
        var result = await overview.HandleAsync(new GetGstReturnPeriodsQuery(shop.Id, owner.Id, 2026),
            CancellationToken.None);
        Assert.False(result.IsError);
        Assert.Equal(expected, result.Value.Applicable);
    }
    [Fact]
    public async Task TaxProfileSaveReturnsEligibilityFromSavedRegistration()
    {
        var owner = User.CreateWithEmail("save@example.test", "hash", "Shop", "Owner");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        var session = _setup.Member(shop.Id, owner, ShopRole.Owner, shop);
        var updates = Substitute.For<IShopUpdatesNotifier>();
        var leases = Substitute.For<IInvoiceLeaseRepository>();
        leases.GetActiveByShopAsync(Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<InvoiceLease>());
        var allocator = Substitute.For<IInvoiceNumberAllocator>();
        allocator.ClaimSeriesAsync(Arg.Any<InvoiceSeriesKey>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr.ErrorOr<ClaimedInvoiceSeries>>(new ClaimedInvoiceSeries(Guid.NewGuid(), "A/2627/", 1)));
        var handler = new DeclareShopTaxProfileCommandHandler(
            _setup.Access,
            Substitute.For<IBankAccountRepository>(),
            leases,
            allocator,
            new Intelibill.Infrastructure.Services.Time.BusinessClock(TimeProvider.System),
            TimeProvider.System,
            updates);
        var profile = new ShopTaxProfileInput("Main", "29", TaxRegime.Regular, "A", EInvoiceStatus.BelowThreshold);
        var result = await handler.HandleAsync(new DeclareShopTaxProfileCommand(owner.Id, shop.Id, profile,
            "29aapfu0939f1zr")
        { Session = session }, CancellationToken.None);
        Assert.False(result.IsError);
        Assert.True(result.Value.CanUseGstReturns);
        await updates.Received(1).NotifyShopUpdateAsync("ShopTaxProfileChanged", shop.Id,
            Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<DateTimeOffset>(), CancellationToken.None);
    }
    [Theory]
    [InlineData(ShopRole.Manager, false)]
    [InlineData(ShopRole.Staff, true)]
    public async Task OverviewKeepsExistingRoleRestriction(ShopRole role, bool denied)
    {
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        var user = User.CreateWithEmail("role@example.test", "hash", "Shop", "Member");
        var declaration = shop.DeclareTaxProfile("Main", "29", TaxRegime.Regular, "29AAPFU0939F1ZR", "A",
            EInvoiceStatus.BelowThreshold, user.Id, DateTimeOffset.UtcNow);
        Assert.False(declaration.IsError);
        _setup.Member(shop.Id, user, role, shop);
        var clock = Substitute.For<IBusinessClock>();
        clock.Today(Arg.Any<string>()).Returns(new DateOnly(2026, 6, 1));
        var filing = Substitute.For<IGstFilingProfileReader>();
        filing.HistoryAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(new GstFilingProfileHistory([]));
        var handler = new GetGstReturnPeriodsQueryHandler(_setup.Shops, filing,
            Substitute.For<IGstReturnPeriodRepository>(), clock);
        var result = await handler.HandleAsync(new GetGstReturnPeriodsQuery(shop.Id, user.Id, 2026), CancellationToken.None);
        Assert.Equal(denied, result.IsError);
        if (denied)
        {
            Assert.Equal("GstReturn.OwnerOrManagerRequired", result.FirstError.Code);
        }
    }
}
