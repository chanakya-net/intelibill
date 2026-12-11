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

public partial class ExportSalesQueryHandlerTests
{
    [Fact]
    public async Task Handle_WhenPdfDatasetExceedsRowLimit_ReturnsValidationError_AndDoesNotRender()
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);

        var rows = Enumerable.Range(1, 2001)
            .Select(
                i => new SalesExportSummaryRowDto(
                    $"INV-{i:D4}",
                    DateTimeOffset.UtcNow,
                    DateOnly.FromDateTime(DateTime.UtcNow),
                    null,
                    "Cash",
                    0m,
                    0m,
                    0m,
                    0m,
                    0m,
                    0m,
                    0m,
                    null,
                    0m,
                    0m,
                    0m,
                    0m,
                    false,
                    0))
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

        await VerifyPdfLimitAsync(user, shop);
    }

    private async Task VerifyPdfLimitAsync(User user, Shop shop)
    {
        _snapshot.CountAsync(
            Arg.Any<Guid>(),
            Arg.Any<ExportWindow>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>()).Returns(new ExportCounts(2001, 4002));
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
        await _datasetBuilder.DidNotReceive().BuildAsync(
            Arg.Any<IExportReadSnapshot>(),
            Arg.Any<Shop>(),
            Arg.Any<User>(),
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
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
            [new SalesExportLineItemRowDto(
                "INV-001",
                DateTimeOffset.UtcNow,
                DateOnly.FromDateTime(DateTime.UtcNow),
                "Alice",
                "Apple",
                1m,
                10m,
                0m,
                0m,
                5m,
                10m,
                0.5m,
                10.5m,
                false,
                0m,
                null,
                null)],
            Array.Empty<SalesExportTaxBreakupDto>(),
            []);
        var expectedResult = new SalesExportResult(
            [1, 2, 3],
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "sales.xlsx");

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
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Handle_WhenPdfLineItemDatasetExceedsRowLimit_ReturnsValidationError_AndDoesNotRender()
#pragma warning restore CA1506
    {
        var user = MakeUser();
        var shop = MakeShop();
        var ownerMembership = MakeMembership(shop.Id, user.Id, ShopRole.Owner);

        var rows = Enumerable.Range(1, 2001)
            .Select(
                i => new SalesExportLineItemRowDto(
                    $"INV-{i:D4}",
                    DateTimeOffset.UtcNow,
                    DateOnly.FromDateTime(DateTime.UtcNow),
                    null,
                    "Item",
                    1m,
                    1m,
                    0m,
                    0m,
                    0m,
                    1m,
                    0m,
                    1m,
                    false,
                    0m,
                    null,
                    null))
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

        _snapshot.CountAsync(
            Arg.Any<Guid>(),
            Arg.Any<ExportWindow>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>()).Returns(new ExportCounts(2001, 4002));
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
    [InlineData("pdf", "lineItems", 2001, 1, "Export.PdfRowLimitExceeded")]
    [InlineData("xlsx", "summary", 1, 50001, "Export.ReadLimitExceeded")]
    public async Task OversizedExport_DoesNotLoadDatasetOrRender(string format, string level, long output, long sources, string code)
    {
        var user = MakeUser();
        var shop = MakeShop();
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(
            user.Id,
            shop.Id,
            Arg.Any<CancellationToken>()).Returns(MakeMembership(shop.Id, user.Id, ShopRole.Owner));
        _snapshot.CountAsync(
            shop.Id,
            Arg.Any<ExportWindow>(),
            Arg.Any<string>(),
            format,
            Arg.Any<CancellationToken>()).Returns(new ExportCounts(output, sources));
        var result = await CreateHandler().Handle(
            new(user.Id, shop.Id, format, level, new(2026, 6, 1), new(2026, 6, 30)),
            CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Equal(code, result.FirstError.Code);
        await _datasetBuilder.DidNotReceive().BuildAsync(
            Arg.Any<IExportReadSnapshot>(),
            Arg.Any<Shop>(),
            Arg.Any<User>(),
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await _snapshot.DidNotReceive().ReadPageAsync(
            Arg.Any<Guid>(),
            Arg.Any<ExportWindow>(),
            Arg.Any<string>(),
            Arg.Any<ExportCursor>(),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
        await _snapshot.Received(1).DisposeAsync();
        await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        await _excelRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PdfBoundary2000_DisposesSnapshotBeforeRender_AndHonorsCancellation(bool cancel)
#pragma warning restore CA1506
    {
        var user = MakeUser();
        var shop = MakeShop();
        using var cancellation = new CancellationTokenSource();
        _userRepository.GetByIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(user);
        _shopRepository.GetByIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(shop);
        _shopRepository.GetMembershipAsync(
            user.Id,
            shop.Id,
            Arg.Any<CancellationToken>()).Returns(MakeMembership(shop.Id, user.Id, ShopRole.Owner));
        _snapshot.CountAsync(
            shop.Id,
            Arg.Any<ExportWindow>(),
            SalesExportLevel.Summary,
            "pdf",
            Arg.Any<CancellationToken>()).Returns(new ExportCounts(2000, 4000));
        var disposed = false;
#pragma warning disable CA2012 // NSubstitute configures the ValueTask call; it does not consume it.
        _snapshot.DisposeAsync().Returns(_ => { disposed = true; return ValueTask.CompletedTask; });
#pragma warning restore CA2012
        var dataset = new SalesExportDatasetDto(
            new(shop.Name, null, null, "User", DateTimeOffset.UtcNow, new(2026, 6, 1), new(2026, 6, 30), "summary"),
            [],
            [],
            [],
            []);
        _datasetBuilder.BuildAsync(
            _snapshot,
            shop,
            user,
            Arg.Any<DateOnly>(),
            Arg.Any<DateOnly>(),
            "summary",
            Arg.Any<CancellationToken>()).Returns(_ =>
            {
                if (cancel)
                {
                    cancellation.Cancel();
                }
                return dataset;
            });
        _pdfRenderer.RenderAsync(dataset, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Assert.True(disposed);
            return new SalesExportResult([1], "application/pdf", "test.pdf");
        });
        var operation = () => CreateHandler().Handle(
            new(user.Id, shop.Id, "pdf", "summary", new(2026, 6, 1), new(2026, 6, 30)),
            cancellation.Token);
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(operation);
            await _pdfRenderer.DidNotReceive().RenderAsync(Arg.Any<SalesExportDatasetDto>(), Arg.Any<CancellationToken>());
        }
        else
        {
            Assert.False((await operation()).IsError);
        }

        Assert.True(disposed);
    }
}
