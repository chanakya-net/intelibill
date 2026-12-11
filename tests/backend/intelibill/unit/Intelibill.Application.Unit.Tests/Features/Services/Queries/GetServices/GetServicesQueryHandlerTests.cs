using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Services.Queries.GetServices;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Services.Queries.GetServices;

public class GetServicesQueryHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IServiceRepository _serviceRepository = Substitute.For<IServiceRepository>();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly IGstFilingProfileReader _gstFilingProfileReader = Substitute.For<IGstFilingProfileReader>();
    private readonly IBusinessClock _businessClock = Substitute.For<IBusinessClock>();

    private GetServicesQueryHandler CreateSut() =>
        new(
            _userRepository,
            _serviceRepository,
            _shopRepository,
            _gstFilingProfileReader,
            _businessClock);

    [Fact]
    public async Task HandleAsync_ForRegularShop_ComputesGapCountsAndFiltersByRequestedGap()
    {
        var (owner, shop) = ArrangeShop(TaxRegime.Regular);
        _businessClock.Today(shop.BusinessTimeZoneId).Returns(new DateOnly(2026, 11, 3));
        _gstFilingProfileReader.InForceOnAsync(shop.Id, new DateOnly(2026, 11, 3), Arg.Any<CancellationToken>())
            .Returns(
                new GstFilingProfileInForce(1, new DateOnly(2026, 4, 1), GstFilingFrequency.Monthly, AggregateTurnoverBand.AboveFiveCrore));

        var missingHsn = Service.Create(shop.Id, "SRV-1", "Missing", null, 100m, null, 18m, false, true, owner.Id, GstSupplyClass.Taxable);
        var shortHsn = Service.Create(shop.Id, "SRV-2", "Short", null, 100m, "9987", 18m, false, true, owner.Id, GstSupplyClass.Taxable);
        var zeroTaxable = Service.Create(shop.Id, "SRV-3", "Zero", null, 100m, "998719", 0m, false, true, owner.Id, GstSupplyClass.Taxable);
        var nonGstNoHsn = Service.Create(shop.Id, "SRV-4", "NonGst", null, 100m, null, 0m, false, true, owner.Id, GstSupplyClass.NonGst);
        var inactive = Service.Create(shop.Id, "SRV-5", "Inactive", null, 100m, null, 0m, false, false, owner.Id, GstSupplyClass.Taxable);

        _serviceRepository.GetByShopIdAsync(shop.Id, true, null, Arg.Any<CancellationToken>())
            .Returns([missingHsn, shortHsn, zeroTaxable, nonGstNoHsn, inactive]);

        var result = await CreateSut().HandleAsync(
            new GetServicesQuery(owner.Id, shop.Id, IncludeInactive: true, GstGap: GstCatalogueGap.ShortHsn),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(new GstGapCounts(MissingHsn: 1, ShortHsn: 1, ClassRequired: 1), result.Value.GstGaps);
        var only = Assert.Single(result.Value.Services);
        Assert.Equal("Short", only.Name);
    }

    [Fact]
    public async Task HandleAsync_ForCompositionShop_ReturnsZeroGaps()
    {
        var (owner, shop) = ArrangeShop(TaxRegime.Composition);
        var noHsn = Service.Create(shop.Id, "SRV-1", "NoHsn", null, 100m, null, 0m, false, true, owner.Id, GstSupplyClass.Taxable);
        _serviceRepository.GetByShopIdAsync(shop.Id, true, null, Arg.Any<CancellationToken>())
            .Returns([noHsn]);

        var result = await CreateSut().HandleAsync(
            new GetServicesQuery(owner.Id, shop.Id, IncludeInactive: true),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(GstGapCounts.Zero, result.Value.GstGaps);
        Assert.Single(result.Value.Services);
    }

    private (User Owner, Shop Shop) ArrangeShop(TaxRegime regime)
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var gstin = regime == TaxRegime.Unregistered ? null : "29AAPFU0939F1ZR";
        var shop = Shop.Create("Main", "Address", "City", "Karnataka", "560001", null, null, gstin);
        Assert.False(shop.DeclareTaxProfile(
            "Main Pvt Ltd", "29", regime, gstin, null, EInvoiceStatus.BelowThreshold, owner.Id, DateTimeOffset.UtcNow).IsError);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));
        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        return (owner, shop);
    }
}
