using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Sales;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Unit.Tests.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Exports.Sales.Queries.ExportSales;

public class ExportSalesQueryHandlerTests
{
    private readonly IExportReadStore _readStore = Substitute.For<IExportReadStore>();
    private readonly IExportReadSnapshot _snapshot = Substitute.For<IExportReadSnapshot>();

    public ExportSalesQueryHandlerTests()
    {
        _readStore.OpenSnapshotAsync(Arg.Any<CancellationToken>()).Returns(_snapshot);
        _snapshot.CountAsync(Arg.Any<Guid>(), Arg.Any<ExportWindow>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ExportCounts(0, 0));
    }

    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IShopRepository _shopRepository = Substitute.For<IShopRepository>();
    private readonly ISalesExportDatasetBuilder _datasetBuilder = Substitute.For<ISalesExportDatasetBuilder>();
    private readonly ISalesExcelExportRenderer _excelRenderer = Substitute.For<ISalesExcelExportRenderer>();
    private readonly ISalesPdfExportRenderer _pdfRenderer = Substitute.For<ISalesPdfExportRenderer>();
    private readonly ISalesTallyXmlExportRenderer _tallyRenderer = Substitute.For<ISalesTallyXmlExportRenderer>();
    private readonly IExportFileNameBuilder _fileNameBuilder = Substitute.For<IExportFileNameBuilder>();
    private readonly IShopTallySettingsRepository _tallySettingsRepository = Substitute.For<IShopTallySettingsRepository>();

    private ExportSalesQueryHandler CreateHandler() =>
        new(
            _userRepository,
            _shopRepository,
            _datasetBuilder,
            _excelRenderer,
            _pdfRenderer,
            _tallyRenderer,
            _fileNameBuilder,
            BusinessTestDoubles.RealClock(),
            _readStore,
            _tallySettingsRepository);

    private static User MakeUser() =>
        User.CreateWithEmail("export@test.com", "hash", "Export", "User");

    private static Shop MakeShop() =>
        Shop.Create("Test Shop", "123 Main St", "City", "State", "560001", null, null, null);

    private static ShopMembership MakeMembership(Guid shopId, Guid userId, ShopRole role) =>
        ShopMembership.Create(shopId, userId, role, true);

    [Fact]
    public async Task Handle_WhenUserNotFound_ReturnsUserNotFoundError()
    {
        var userId = Guid.NewGuid();
        var shopId = Guid.NewGuid();

        _userRepository.GetByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns((User?)null);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            userId,
            shopId,
            "xlsx",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("user.NotFound", result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenShopNotFound_ReturnsShopNotFoundError()
    {
        var user = MakeUser();
        var shopId = Guid.NewGuid();

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(user);
        _shopRepository.GetByIdAsync(shopId, Arg.Any<CancellationToken>())
            .Returns((Shop?)null);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shopId,
            "xlsx",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.ShopNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenMembershipNotFound_ReturnsMembershipNotFoundError()
    {
        var user = MakeUser();
        var shop = MakeShop();

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns((ShopMembership?)null);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "xlsx",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenUserIsStaff_ReturnsForbiddenError()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var staffMembership = MakeMembership(shop.Id, user.Id, ShopRole.Staff);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(staffMembership);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "xlsx",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Export.UserIsNotOwnerOrManager.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task Handle_WhenUserIsOwner_PassesAuthorizationCheck()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ownerMembership);
        _fileNameBuilder.BuildFileName(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>())
            .Returns("test-shop-sales-summary.xlsx");
        _fileNameBuilder.GetContentType(Arg.Any<string>())
            .Returns("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        _excelRenderer.RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>())
            .Returns(new SalesExportResult(Array.Empty<byte>(), "ct", "fn"));

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "xlsx",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        // Should not return authorization error
        Assert.False(result.IsError);
        await _tallySettingsRepository.DidNotReceive().GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenUserIsManager_PassesAuthorizationCheck()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var managerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Manager);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(managerMembership);
        _fileNameBuilder.BuildFileName(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>())
            .Returns("test-shop-sales-summary.xlsx");
        _fileNameBuilder.GetContentType(Arg.Any<string>())
            .Returns("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        _excelRenderer.RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>())
            .Returns(new SalesExportResult(Array.Empty<byte>(), "ct", "fn"));

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "xlsx",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        // Should not return authorization error
        Assert.False(result.IsError);
    }

    [Fact]
    public async Task Handle_WhenFormatHasMixedCase_TallyXml_UsesTallyRendererWithLineItemDataset()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);
        var dataset = new SalesExportDatasetDto(
            new SalesExportMetadataDto(
                "Test Shop",
                null,
                null,
                "Export User",
                DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
                DateOnly.FromDateTime(DateTime.UtcNow),
                "summary"),
            Array.Empty<SalesExportSummaryRowDto>(),
            Array.Empty<SalesExportLineItemRowDto>(),
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);
        var expectedResult = new SalesExportResult(Array.Empty<byte>(), "application/xml", "sales.xml");

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>())
            .Returns(ownerMembership);
        _datasetBuilder.BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            SalesExportLevel.LineItems,
            Arg.Any<CancellationToken>())
            .Returns(dataset);
        _fileNameBuilder.BuildFileName(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>())
            .Returns("test-shop-sales-tally.zip");
        _fileNameBuilder.GetContentType(Arg.Any<string>())
            .Returns("application/zip");
        var tallySettings = ShopTallySettings.Create(shop.Id);
        tallySettings.ChangeCompanyName("Green Mart Retail", user.Id, DateTimeOffset.UtcNow);
        _tallySettingsRepository.GetAsync(shop.Id, Arg.Any<CancellationToken>())
            .Returns(tallySettings);
        _tallyRenderer.RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<TallyExportOptions>(), Arg.Any<CancellationToken>())
            .Returns(expectedResult);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "TaLlYxMl",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        await _tallyRenderer.Received(1).RenderAsync(
            dataset,
            Arg.Is<TallyExportOptions>(options => options.CompanyName == "Green Mart Retail"),
            Arg.Any<CancellationToken>());
        await _tallySettingsRepository.Received(1).GetAsync(shop.Id, Arg.Any<CancellationToken>());
        await _datasetBuilder.Received(1).BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            SalesExportLevel.LineItems,
            Arg.Any<CancellationToken>());
        await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _excelRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenTallyRendererRefuses_ReturnsEveryDiagnostic_AndNoFile()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);
        var dataset = new SalesExportDatasetDto(
            new SalesExportMetadataDto("Test Shop", null, null, "Export User", DateTimeOffset.UtcNow, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), SalesExportLevel.LineItems),
            Array.Empty<SalesExportSummaryRowDto>(),
            Array.Empty<SalesExportLineItemRowDto>(),
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);
        List<ErrorOr.Error> refusal =
        [
            Errors.Export.VoucherUnbalanced("INV-001", 118m, 117.99m),
            Errors.Export.VoucherUnbalanced("INV-002", 100m, 99.99m),
        ];

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ownerMembership);
        _datasetBuilder.BuildAsync(_snapshot, shop, user, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), SalesExportLevel.LineItems, Arg.Any<CancellationToken>())
            .Returns(dataset);
        _tallyRenderer.RenderAsync(dataset, Arg.Any<TallyExportOptions>(), Arg.Any<CancellationToken>()).Returns(refusal);

        var result = await CreateHandler().Handle(
            new ExportSalesQuery(user.Id, shop.Id, SalesExportFormat.TallyXml, SalesExportLevel.Summary, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(refusal.Select(e => (e.Code, e.Description)), result.Errors.Select(e => (e.Code, e.Description)));
        _fileNameBuilder.DidNotReceive().BuildFileName(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>());
    }

    [Fact]
    public async Task Handle_WhenFormatIsPdf_Summary_UsesPdfRenderer()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);
        var dataset = new SalesExportDatasetDto(
            new SalesExportMetadataDto(
                shop.Name,
                null,
                null,
                "Export User",
                DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
                DateOnly.FromDateTime(DateTime.UtcNow),
                SalesExportLevel.Summary),
            Array.Empty<SalesExportSummaryRowDto>(),
            Array.Empty<SalesExportLineItemRowDto>(),
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);
        var expectedResult = new SalesExportResult([1, 2, 3], "application/pdf", "sales.pdf");

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ownerMembership);
        _datasetBuilder.BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            SalesExportLevel.Summary,
            Arg.Any<CancellationToken>()).Returns(dataset);
        _fileNameBuilder.BuildFileName(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>())
            .Returns("test-shop-sales-summary.pdf");
        _fileNameBuilder.GetContentType(Arg.Any<string>()).Returns("application/pdf");
        _pdfRenderer.RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>()).Returns(expectedResult);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "pdf",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        await _pdfRenderer.Received(1).RenderAsync(dataset, Arg.Any<CancellationToken>());
        await _excelRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _tallyRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<TallyExportOptions>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenFormatIsPdf_LineItems_UsesPdfRenderer()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);
        var dataset = new SalesExportDatasetDto(
            new SalesExportMetadataDto(
                shop.Name,
                null,
                null,
                "Export User",
                DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
                DateOnly.FromDateTime(DateTime.UtcNow),
                SalesExportLevel.LineItems),
            Array.Empty<SalesExportSummaryRowDto>(),
            [new SalesExportLineItemRowDto("INV-001", DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow), "Alice", "Apple", 1m, 10m, 0m, 0m, 5m, 10m, 0.5m, 10.5m, false, 0m, null, null)],
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);
        var expectedResult = new SalesExportResult([1, 2, 3], "application/pdf", "sales.pdf");

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ownerMembership);
        _datasetBuilder.BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            SalesExportLevel.LineItems,
            Arg.Any<CancellationToken>()).Returns(dataset);
        _fileNameBuilder.BuildFileName(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>())
            .Returns("test-shop-sales-lineitems.pdf");
        _fileNameBuilder.GetContentType(Arg.Any<string>()).Returns("application/pdf");
        _pdfRenderer.RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>()).Returns(expectedResult);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "pdf",
            "lineItems",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        await _pdfRenderer.Received(1).RenderAsync(dataset, Arg.Any<CancellationToken>());
        await _excelRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _tallyRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<TallyExportOptions>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenPdfDatasetExceedsRowLimit_ReturnsValidationError_AndDoesNotRender()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);

        var rows = Enumerable.Range(1, 2001)
            .Select(i => new SalesExportSummaryRowDto($"INV-{i:D4}", DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow), null, "Cash", 0m, 0m, 0m, 0m, 0m, 0m, 0m, null, 0m, 0m, 0m, 0m, false, 0))
            .ToArray();

        var dataset = new SalesExportDatasetDto(
            new SalesExportMetadataDto(
                shop.Name,
                null,
                null,
                "Export User",
                DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
                DateOnly.FromDateTime(DateTime.UtcNow),
                SalesExportLevel.Summary),
            rows,
            Array.Empty<SalesExportLineItemRowDto>(),
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ownerMembership);
        _datasetBuilder.BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            SalesExportLevel.Summary,
            Arg.Any<CancellationToken>()).Returns(dataset);

        _snapshot.CountAsync(Arg.Any<Guid>(), Arg.Any<ExportWindow>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ExportCounts(2001, 4002));
        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "pdf",
            "summary",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Export.PdfRowLimitExceeded", result.FirstError.Code);
        await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _datasetBuilder.DidNotReceive().BuildAsync(Arg.Any<IExportReadSnapshot>(), Arg.Any<Shop>(), Arg.Any<User>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenFormatIsXlsx_LineItems_UsesExcelRendererWithLineItemDataset()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);
        var dataset = new SalesExportDatasetDto(
            new SalesExportMetadataDto(
                shop.Name,
                null,
                null,
                "Export User",
                DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
                DateOnly.FromDateTime(DateTime.UtcNow),
                SalesExportLevel.LineItems),
            Array.Empty<SalesExportSummaryRowDto>(),
            [new SalesExportLineItemRowDto("INV-001", DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow), "Alice", "Apple", 1m, 10m, 0m, 0m, 5m, 10m, 0.5m, 10.5m, false, 0m, null, null)],
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);
        var expectedResult = new SalesExportResult([1, 2, 3], "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "sales.xlsx");

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ownerMembership);
        _datasetBuilder.BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            SalesExportLevel.LineItems,
            Arg.Any<CancellationToken>()).Returns(dataset);
        _fileNameBuilder.BuildFileName(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>())
            .Returns("test-shop-sales-lineitems.xlsx");
        _fileNameBuilder.GetContentType(Arg.Any<string>()).Returns("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        _excelRenderer.RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>()).Returns(expectedResult);

        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "xlsx",
            "lineItems",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        await _excelRenderer.Received(1).RenderAsync(dataset, Arg.Any<CancellationToken>());
        await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _tallyRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<TallyExportOptions>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenPdfLineItemDatasetExceedsRowLimit_ReturnsValidationError_AndDoesNotRender()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);

        var rows = Enumerable.Range(1, 2001)
            .Select(i => new SalesExportLineItemRowDto($"INV-{i:D4}", DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow), null, "Item", 1m, 1m, 0m, 0m, 0m, 1m, 0m, 1m, false, 0m, null, null))
            .ToArray();

        var dataset = new SalesExportDatasetDto(
            new SalesExportMetadataDto(
                shop.Name,
                null,
                null,
                "Export User",
                DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
                DateOnly.FromDateTime(DateTime.UtcNow),
                SalesExportLevel.LineItems),
            Array.Empty<SalesExportSummaryRowDto>(),
            rows,
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);

        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(ownerMembership);
        _datasetBuilder.BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            SalesExportLevel.LineItems,
            Arg.Any<CancellationToken>()).Returns(dataset);

        _snapshot.CountAsync(Arg.Any<Guid>(), Arg.Any<ExportWindow>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ExportCounts(2001, 4002));
        var handler = CreateHandler();
        var query = new ExportSalesQuery(
            user.Id,
            shop.Id,
            "pdf",
            "lineItems",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow));

        var result = await handler.Handle(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Export.PdfRowLimitExceeded", result.FirstError.Code);
        await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
    }
    [Theory]
    [InlineData("xlsx", "summary", 50001, 1, "Export.RowLimitExceeded")]
    [InlineData("tallyXml", "summary", 50001, 1, "Export.RowLimitExceeded")]
    [InlineData("pdf", "lineItems", 2001, 1, "Export.PdfRowLimitExceeded")]
    [InlineData("xlsx", "summary", 1, 50001, "Export.ReadLimitExceeded")]
    public async Task OversizedExport_DoesNotLoadDatasetOrRender(string format, string level, long output, long sources, string code)
    {
        var user = MakeUser(); var shop = MakeShop();
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(MakeMembership(shop.Id, user.Id, ShopRole.Owner));
        _snapshot.CountAsync(shop.Id, Arg.Any<ExportWindow>(), Arg.Any<string>(), format, Arg.Any<CancellationToken>()).Returns(new ExportCounts(output, sources));
        var result = await CreateHandler().Handle(new(user.Id, shop.Id, format, level, new(2026, 6, 1), new(2026, 6, 30)), CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Equal(code, result.FirstError.Code);
        await _datasetBuilder.DidNotReceive().BuildAsync(Arg.Any<IExportReadSnapshot>(), Arg.Any<Shop>(), Arg.Any<User>(), Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _snapshot.DidNotReceive().ReadPageAsync(Arg.Any<Guid>(), Arg.Any<ExportWindow>(), Arg.Any<string>(), Arg.Any<ExportCursor>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _snapshot.Received(1).DisposeAsync();
        await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _excelRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _tallyRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<TallyExportOptions>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PdfBoundary2000_DisposesSnapshotBeforeRender_AndHonorsCancellation(bool cancel)
    {
        var user = MakeUser(); var shop = MakeShop();
        using var cancellation = new CancellationTokenSource();
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(user.Id, shop.Id, Arg.Any<CancellationToken>()).Returns(MakeMembership(shop.Id, user.Id, ShopRole.Owner));
        _snapshot.CountAsync(shop.Id, Arg.Any<ExportWindow>(), SalesExportLevel.Summary, "pdf", Arg.Any<CancellationToken>()).Returns(new ExportCounts(2000, 4000));
        var disposed = false;
#pragma warning disable CA2012 // NSubstitute configures the ValueTask call; it does not consume it.
        _snapshot.DisposeAsync().Returns(_ => { disposed = true; return ValueTask.CompletedTask; });
#pragma warning restore CA2012
        var dataset = new SalesExportDatasetDto(new(shop.Name, null, null, "User", DateTimeOffset.UtcNow, new(2026, 6, 1), new(2026, 6, 30), "summary"), [], [], [], []);
        _datasetBuilder.BuildAsync(_snapshot, shop, user, Arg.Any<DateOnly>(), Arg.Any<DateOnly>(), "summary", Arg.Any<CancellationToken>()).Returns(_ => { if (cancel) cancellation.Cancel(); return dataset; });
        _pdfRenderer.RenderAsync(dataset, Arg.Any<CancellationToken>()).Returns(_ => { Assert.True(disposed); return new SalesExportResult([1], "application/pdf", "test.pdf"); });
        var operation = () => CreateHandler().Handle(new(user.Id, shop.Id, "pdf", "summary", new(2026, 6, 1), new(2026, 6, 30)), cancellation.Token);
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(operation);
            await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        }
        else Assert.False((await operation()).IsError);
        Assert.True(disposed);
    }

}
