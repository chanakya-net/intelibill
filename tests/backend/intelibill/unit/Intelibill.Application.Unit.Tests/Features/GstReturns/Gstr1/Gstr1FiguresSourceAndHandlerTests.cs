using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Queries.ExportGstr1;
using Intelibill.Application.Features.GstReturns.Gstr1.Queries.GetGstr1Summary;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.GstReturns.Gstr1;

public sealed class Gstr1FiguresSourceAndHandlerTests
{
    private const string SellerGstin = "29ZZZZZ1001Q1Z1";

    [Fact]
    public async Task FiguresSource_RefusesWithGstr1BlockingIssues_WhenSnapshotlessSalesExist()
    {
        var (loader, key) = CreateLoader(
            today: new DateOnly(2026, 12, 5),
            snapshotlessCount: 2);
        var source = new Gstr1FiguresSource(GstReturnType.Gstr1, loader);

        var result = await source.ComputeAsync(key);

        Assert.True(result.IsError);
        var error = Assert.Single(result.Errors);
        Assert.Equal("GstReturn.Gstr1BlockingIssues", error.Code);
#pragma warning disable xUnit2032 // Keep the original assertion and its failure diagnostics.
        var codes = Assert.IsAssignableFrom<IReadOnlyList<string>>(error.Metadata!["codes"]);
#pragma warning restore xUnit2032
        Assert.Contains(Gstr1ChecklistCodes.SnapshotlessSales, codes);
    }

    [Fact]
    public async Task FiguresSource_AllowsPeriodNotEndedToReachEntityPrepareCheck()
    {
        var (loader, key) = CreateLoader(
            today: new DateOnly(2026, 11, 20),
            snapshotlessCount: 0);
        var source = new Gstr1FiguresSource(GstReturnType.Gstr1, loader);

        var result = await source.ComputeAsync(key);

        Assert.False(result.IsError);
        Assert.Equal(64, result.Value.Hash.Length);
    }

    [Fact]
    public async Task GetGstr1SummaryQueryHandler_RefusesCashierRole()
    {
        var shopRepo = Substitute.For<IShopRepository>();
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        shopRepo.GetActiveRoleAsync(userId, shopId, Arg.Any<CancellationToken>()).Returns(ShopRole.Staff);
        var provider = Substitute.For<IGstr1SummaryProvider>();
        var handler = new GetGstr1SummaryQueryHandler(shopRepo, provider);

        var result = await handler.HandleAsync(
            new GetGstr1SummaryQuery(shopId, userId, GstReturnType.Gstr1, new DateOnly(2026, 11, 1)),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("GstReturn.OwnerOrManagerRequired", result.FirstError.Code);
    }

    [Fact]
    public async Task ExportGstr1QueryHandler_RefusesUnsupportedFormat()
    {
        var (loader, key) = CreateLoader(today: new DateOnly(2026, 12, 5), snapshotlessCount: 0);
        var shopRepo = Substitute.For<IShopRepository>();
        var userId = Guid.NewGuid();
        shopRepo.GetActiveRoleAsync(userId, key.ShopId, Arg.Any<CancellationToken>()).Returns(ShopRole.Manager);
        var handler = new ExportGstr1QueryHandler(
            shopRepo,
            loader,
            Substitute.For<IGstr1ExcelRenderer>(),
            Substitute.For<IExportFileNameBuilder>());

        var result = await handler.HandleAsync(
            new ExportGstr1Query(key.ShopId, userId, GstReturnType.Gstr1, key.PeriodStart, "csv"),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Export.UnsupportedFormat", result.FirstError.Code);
    }

    [Fact]
    public async Task Loader_ReadsAQuarterAboveTheGeneralExportLimit()
    {
        var (loader, key) = CreateLoader(
            today: new DateOnly(2026, 12, 5),
            snapshotlessCount: 0,
            outwardRowCount: 90_000);

        var result = await loader.LoadAsync(key.ShopId, GstReturnType.Gstr1, key.PeriodStart, "json", CancellationToken.None);

        Assert.False(result.IsError);
    }

    [Fact]
    public async Task Loader_RefusesAboveTheStatutoryReturnLimit()
    {
        var (loader, key) = CreateLoader(
            today: new DateOnly(2026, 12, 5),
            snapshotlessCount: 0,
            outwardRowCount: ExportReadLimits.StatutoryReturnRows + 1);

        var result = await loader.LoadAsync(key.ShopId, GstReturnType.Gstr1, key.PeriodStart, "json", CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Export.ReadLimitExceeded", result.FirstError.Code);
        Assert.Equal(ExportReadLimits.StatutoryReturnRows, result.FirstError.Metadata!["limit"]);
    }

    private static (Gstr1ReportLoader Loader, GstReturnPeriodKey Key) CreateLoader(
        DateOnly today,
        int snapshotlessCount,
        long outwardRowCount = 0)
    {
        var shop = CreateTaxRegisteredShop();

        var shopRepo = Substitute.For<IShopRepository>();
        shopRepo.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);

        var profileReader = Substitute.For<IGstFilingProfileReader>();
        profileReader.InForceOnAsync(shop.Id, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns((GstFilingProfileInForce?)null);

        var periodRepo = Substitute.For<IGstReturnPeriodRepository>();
        var snapshot = Substitute.For<IGstReturnReadSnapshot>();
        snapshot.CountOutwardRowsAsync(shop.Id, Arg.Any<IReadOnlyList<int>>(), Arg.Any<CancellationToken>())
            .Returns(outwardRowCount);
        snapshot.ReadOutwardRowsPageAsync(
                shop.Id,
                Arg.Any<IReadOnlyList<int>>(),
                Arg.Any<Gstr1OutwardCursor?>(),
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Array.Empty<Gstr1OutwardRow>());
        snapshot.ReadExpiredLeasesAsync(shop.Id, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<Gstr1ExpiredLeaseFact>());
        snapshot.ReadChecklistFactsAsync(
                Arg.Any<GstReturnPeriodKey>(),
                Arg.Any<GstFilingFrequency>(),
                Arg.Any<IReadOnlyList<Gstr1OutwardRow>>(),
                Arg.Any<CancellationToken>())
            .Returns(new Gstr1ChecklistFacts(
                snapshotlessCount,
                snapshotlessCount > 0 ? ["OFF-1"] : [],
                0,
                [],
                0,
                [],
                false,
                new HashSet<int>(),
                new Dictionary<string, Gstr1OriginalInvoiceInfo>(),
                new Dictionary<Guid, string>(),
                new Dictionary<Guid, string>()));

        var readStore = Substitute.For<IGstReturnReadStore>();
        readStore.OpenSnapshotAsync(Arg.Any<CancellationToken>()).Returns(snapshot);
        readStore.UseCurrentTransaction().Returns(snapshot);

        var jsonRenderer = Substitute.For<IGstr1JsonRenderer>();
        jsonRenderer.Render(Arg.Any<Gstr1Report>())
            .Returns(new Gstr1RenderedJson(
                "{\"gstin\":\"29ZZZZZ1001Q1Z1\",\"fp\":\"112026\"}",
                new string('a', 64)));

        var clock = Substitute.For<IBusinessClock>();
        clock.Today(Arg.Any<string>()).Returns(today);

        var loader = new Gstr1ReportLoader(
            shopRepo,
            profileReader,
            periodRepo,
            readStore,
            jsonRenderer,
            clock);
        var key = new GstReturnPeriodKey(
            shop.Id,
            SellerGstin,
            GstReturnType.Gstr1,
            GstPeriodKind.Month,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 30));

        return (loader, key);
    }

    private static Shop CreateTaxRegisteredShop()
    {
        var shop = Shop.Create("Test Shop", "1 MG Road", "Bengaluru", "Karnataka", "560001", null, null, null);
        shop.DeclareTaxProfile(
            "Test Shop Legal",
            "29",
            TaxRegime.Regular,
            SellerGstin,
            "A",
            EInvoiceStatus.BelowThreshold,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);
        return shop;
    }
}
