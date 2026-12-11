using Intelibill.Application.Unit.Tests.Common.Time;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.RecordSale;
using Intelibill.Application.Features.Sales.Queries.PreviewSale;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Queries.PreviewSale;

public partial class PreviewSaleQueryHandlerTests
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task Handle_WhenNoEligibleSaleLevelLines_InfoIsReturned()
#pragma warning restore CA1506
    {
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", quantity: 100m);
        var inventory = MakeInventory(shopId, item.Id, quantity: 100m);
        var query = MakeQuery(userId, shopId, batch.Id);
        _userRepository.GetByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns(MakeUser());
        _shopRepository.GetByIdAsync(shopId, Arg.Any<CancellationToken>())
            .Returns(MakeShop());
        _shopRepository.GetMembershipAsync(userId, shopId, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shopId, userId, ShopRole.Owner, true));

        var cmdItem = new RecordSaleItemCommand("BC-001", "B-01", "Rice", 1m, 80m, 50m, 120m, 0m, false, batch.Id, ClientLineKey: "line-1");
        var validated = new ValidatedSaleLine(cmdItem, item, batch, inventory, HasPriceMismatch: false);
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(Task.FromResult<ErrorOr<SaleLineValidationResult>>(
                new SaleLineValidationResult([validated], new Dictionary<Guid, string> { { item.Id, item.Name } })));

        _pricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SalePricingCalculationResult>>(
                new SalePricingCalculationResult(
                    [
                        new SalePricingLineCalculation(
                            batch.Id, 1m, 80m, 50m, 0m, false,
                            50m, 0m, 0m, 50m, 0m, 50m, 0m, 0m, null, null),
                    ],
                    SaleLevelEligibleSubtotal: 0m,
                    TotalTaxableAmount: 50m,
                    TotalTaxAmount: 0m,
                    TotalDiscountAmount: 0m,
                    TotalAmount: 50m,
                    ConfiguredSaleRule: null,
                    Infos: [new SalePricingInfoMessage(
                        "sale_pricing.info.no_eligible_lines_for_configured_sale_discount",
                        "No eligible lines.")])));

        var handler = CreateHandler();
        var result = await handler.Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Contains(result.Value.Infos, i => i.Code == "sale_pricing.info.no_eligible_lines_for_configured_sale_discount");
    }

    [Fact]
    public async Task Handle_WhenDuplicateBatchLinesAndNullClientLineKey_PreservesLineDiscountMapping()
    {
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", quantity: 100m);
        var inventory = MakeInventory(shopId, item.Id, quantity: 100m);

        var query = new PreviewSaleQuery(
            userId,
            shopId,
            new InstantDiscount(InstantDiscountType.None, 0m),
            [
                new PreviewSaleLineQuery(
                    batch.Id, "BC-001", "B-01", "Rice", 1m, 80m, 100m, 120m, 18m, false,
                    new InstantDiscount(InstantDiscountType.Flat, 5m), null),
                new PreviewSaleLineQuery(
                    batch.Id, "BC-001", "B-01", "Rice", 2m, 80m, 100m, 120m, 18m, false,
                    new InstantDiscount(InstantDiscountType.Percentage, 10m), "line-2"),
            ]);
        _userRepository.GetByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns(MakeUser());
        _shopRepository.GetByIdAsync(shopId, Arg.Any<CancellationToken>())
            .Returns(MakeShop());
        _shopRepository.GetMembershipAsync(userId, shopId, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shopId, userId, ShopRole.Owner, true));

        var validatedLines = new List<ValidatedSaleLine>
        {
            new(
                new RecordSaleItemCommand(
                    "BC-001",
                    "B-01",
                    "Rice",
                    1m,
                    80m,
                    100m,
                    120m,
                    18m,
                    false,
                    batch.Id,
                    new InstantDiscount(InstantDiscountType.Flat, 5m)),
                item,
                batch,
                inventory,
                HasPriceMismatch: false),
            new(
                new RecordSaleItemCommand(
                    "BC-001",
                    "B-01",
                    "Rice",
                    2m,
                    80m,
                    100m,
                    120m,
                    18m,
                    false,
                    batch.Id,
                    new InstantDiscount(InstantDiscountType.Percentage, 10m),
                    ClientLineKey: "line-2"),
                item,
                batch,
                inventory,
                HasPriceMismatch: false),
        };

        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(Task.FromResult<ErrorOr<SaleLineValidationResult>>(
                new SaleLineValidationResult(validatedLines, new Dictionary<Guid, string> { { item.Id, item.Name } })));

        await VerifyDuplicateBatchPricingAsync(batch, query);
    }

    private async Task VerifyDuplicateBatchPricingAsync(InventoryBatch batch, PreviewSaleQuery query)
    {
        SalePricingCalculationRequest? capturedRequest = null;
        _pricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedRequest = callInfo.ArgAt<SalePricingCalculationRequest>(0);
                return Task.FromResult<ErrorOr<SalePricingCalculationResult>>(
                    new SalePricingCalculationResult(
                        [
                            new SalePricingLineCalculation(
                                batch.Id,
                                1m,
                                80m,
                                100m,
                                18m,
                                false,
                                100m,
                                5m,
                                0m,
                                95m,
                                17.1m,
                                112.1m,
                                20m,
                                20m,
                                null,
                                null),
                            new SalePricingLineCalculation(
                                batch.Id,
                                2m,
                                80m,
                                100m,
                                18m,
                                false,
                                200m,
                                20m,
                                0m,
                                180m,
                                32.4m,
                                212.4m,
                                40m,
                                20m,
                                null,
                                null),
                        ],
                        SaleLevelEligibleSubtotal: 275m,
                        TotalTaxableAmount: 275m,
                        TotalTaxAmount: 49.5m,
                        TotalDiscountAmount: 25m,
                        TotalAmount: 324.5m,
                        ConfiguredSaleRule: null,
                        Infos: []));
            });

        var handler = CreateHandler();
        var result = await handler.Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedRequest);
        Assert.Equal(2, capturedRequest!.Lines.Count);
        Assert.Equal(InstantDiscountType.Flat, capturedRequest.Lines[0].ItemDiscount.Type);
        Assert.Equal(5m, capturedRequest.Lines[0].ItemDiscount.Value);
        Assert.Equal(InstantDiscountType.Percentage, capturedRequest.Lines[1].ItemDiscount.Type);
        Assert.Equal(10m, capturedRequest.Lines[1].ItemDiscount.Value);
        Assert.Null(result.Value.Lines[0].ClientLineKey);
        Assert.Equal("line-2", result.Value.Lines[1].ClientLineKey);
    }

    [Fact]
    public async Task Handle_WhenServiceLineRequested_PreservesLineTypeAndServiceIdInValidationInput()
    {
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var service = MakeService(shopId);
        var query = new PreviewSaleQuery(
            userId,
            shopId,
            new InstantDiscount(InstantDiscountType.None, 0m),
            [
                new PreviewSaleLineQuery(
                    Guid.Empty, service.Code, string.Empty, service.Name, 1m, 0m, service.Price, service.Price, service.TaxRatePercent,
                    service.TaxIncluded,
                    new InstantDiscount(InstantDiscountType.None, 0m),
                    "line-svc",
                    service.HsnCode,
                    SaleLineType.Service,
                    service.Id),
            ]);
        _userRepository.GetByIdAsync(userId, Arg.Any<CancellationToken>()).Returns(MakeUser());
        _shopRepository.GetByIdAsync(shopId, Arg.Any<CancellationToken>()).Returns(MakeShop());
        _shopRepository.GetMembershipAsync(userId, shopId, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shopId, userId, ShopRole.Owner, true));

        await VerifyServiceProjectionAsync(shopId, service, query);
    }

    private async Task VerifyServiceProjectionAsync(Guid shopId, Service service, PreviewSaleQuery query)
    {
        IReadOnlyList<RecordSaleItemCommand>? capturedItems = null;
        var validatedLines = new List<ValidatedSaleLine>
        {
            new(
                new RecordSaleItemCommand(
                    service.Code,
                    string.Empty,
                    service.Name,
                    1m,
                    0m,
                    service.Price,
                    service.Price,
                    service.TaxRatePercent,
                    service.TaxIncluded,
                    Guid.Empty,
                    new InstantDiscount(InstantDiscountType.None, 0m),
                    "line-svc",
                    service.HsnCode,
                    SaleLineType.Service,
                    service.Id),
                SaleLineType.Service, null, null, null, service, HasPriceMismatch: false),
        };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Do<IReadOnlyList<RecordSaleItemCommand>>(x => capturedItems = x),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(
                Task.FromResult<ErrorOr<SaleLineValidationResult>>(
                    new SaleLineValidationResult(validatedLines, new Dictionary<Guid, string>())));
        _pricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr<SalePricingCalculationResult>>(
                new SalePricingCalculationResult(
                    [new SalePricingLineCalculation(
                        SaleLineType.Service,
                        Guid.Empty,
                        service.Id,
                        1m,
                        0m,
                        service.Price,
                        service.TaxRatePercent,
                        service.TaxIncluded,
                        service.Price,
                        0m,
                        0m,
                        service.Price,
                        0m,
                        service.Price,
                        0m,
                        0m,
                        null,
                        null)],
                    service.Price, service.Price, 0m, 0m, service.Price, null, [])));

        var result = await CreateHandler().Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedItems);
        var capturedItem = Assert.Single(capturedItems!);
        Assert.Equal(SaleLineType.Service, capturedItem.LineType);
        Assert.Equal(service.Id, capturedItem.ServiceId);
    }

    [Fact]
    public async Task Handle_WhenValidatedOrderDiffers_UsesValidatedLineDiscountsForPricing()
    {
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var item = MakeItem(shopId, "BC-001");
        var batch = MakeBatch(shopId, item.Id, "B-01", quantity: 100m);
        var inventory = MakeInventory(shopId, item.Id, quantity: 100m);
        var service = MakeService(shopId, code: "SVC-002", name: "Packing");
        var query = new PreviewSaleQuery(
            userId,
            shopId,
            new InstantDiscount(InstantDiscountType.None, 0m),
            [
                new PreviewSaleLineQuery(
                    Guid.Empty, service.Code, string.Empty, service.Name, 1m, 0m, service.Price, service.Price, service.TaxRatePercent,
                    service.TaxIncluded,
                    new InstantDiscount(InstantDiscountType.None, 0m),
                    "line-service",
                    service.HsnCode,
                    SaleLineType.Service,
                    service.Id),
                new PreviewSaleLineQuery(
                    batch.Id, item.Barcode, batch.BatchNumber, item.Name, 1m, 80m, 100m, 120m, 18m, false,
                    new InstantDiscount(InstantDiscountType.Flat, 5m), "line-goods"),
            ]);
        _userRepository.GetByIdAsync(userId, Arg.Any<CancellationToken>()).Returns(MakeUser());
        _shopRepository.GetByIdAsync(shopId, Arg.Any<CancellationToken>()).Returns(MakeShop());
        _shopRepository.GetMembershipAsync(userId, shopId, Arg.Any<CancellationToken>())
            .Returns(ShopMembership.Create(shopId, userId, ShopRole.Owner, true));

        ConfigureValidationOrder(shopId, item, batch, inventory, service);

        await VerifyPricingOrderAsync(batch, service, query);
    }

    private void ConfigureValidationOrder(
        Guid shopId,
        Item item,
        InventoryBatch batch,
        Domain.Entities.Inventory inventory,
        Service service)
    {
        // Validator returns goods first, then service (different from query order).
        var validatedLines = new List<ValidatedSaleLine>
        {
            new(
                new RecordSaleItemCommand(
                    item.Barcode,
                    batch.BatchNumber,
                    item.Name,
                    1m,
                    80m,
                    100m,
                    120m,
                    18m,
                    false,
                    batch.Id,
                    new InstantDiscount(InstantDiscountType.Flat, 5m),
                    "line-goods"),
                item,
                batch,
                inventory,
                HasPriceMismatch: false),
            new(
                new RecordSaleItemCommand(
                    service.Code,
                    string.Empty,
                    service.Name,
                    1m,
                    0m,
                    service.Price,
                    service.Price,
                    service.TaxRatePercent,
                    service.TaxIncluded,
                    Guid.Empty,
                    new InstantDiscount(InstantDiscountType.None, 0m),
                    "line-service",
                    service.HsnCode,
                    SaleLineType.Service,
                    service.Id),
                SaleLineType.Service, null, null, null, service, HasPriceMismatch: false),
        };
        _saleLineValidator.ValidateLinesAsync(
            shopId,
            Arg.Any<IReadOnlyList<RecordSaleItemCommand>>(),
            Arg.Any<List<string>>(),
            Arg.Any<CancellationToken>(),
            false,
            Arg.Any<SalesGstMode>())
            .Returns(
                Task.FromResult<ErrorOr<SaleLineValidationResult>>(
                    new SaleLineValidationResult(validatedLines, new Dictionary<Guid, string> { { item.Id, item.Name } })));
    }

    private async Task VerifyPricingOrderAsync(InventoryBatch batch, Service service, PreviewSaleQuery query)
    {
        SalePricingCalculationRequest? capturedRequest = null;
        _pricingCalculator.CalculateAsync(Arg.Any<SalePricingCalculationRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedRequest = callInfo.ArgAt<SalePricingCalculationRequest>(0);
                return Task.FromResult<ErrorOr<SalePricingCalculationResult>>(
                    new SalePricingCalculationResult(
                        [
                            new SalePricingLineCalculation(
                                batch.Id,
                                1m,
                                80m,
                                100m,
                                18m,
                                false,
                                100m,
                                5m,
                                0m,
                                95m,
                                17.1m,
                                112.1m,
                                20m,
                                20m,
                                null,
                                null),
                            new SalePricingLineCalculation(
                                SaleLineType.Service,
                                Guid.Empty,
                                service.Id,
                                1m,
                                0m,
                                service.Price,
                                service.TaxRatePercent,
                                service.TaxIncluded,
                                service.Price,
                                0m,
                                0m,
                                service.Price,
                                0m,
                                service.Price,
                                0m,
                                0m,
                                null,
                                null),
                        ],
                        195m, 195m, 17.1m, 5m, 212.1m, null, []));
            });

        var result = await CreateHandler().Handle(query, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(capturedRequest);
        Assert.Equal(2, capturedRequest!.Lines.Count);
        Assert.Equal(InstantDiscountType.Flat, capturedRequest.Lines[0].ItemDiscount.Type);
        Assert.Equal(5m, capturedRequest.Lines[0].ItemDiscount.Value);
        Assert.Equal(InstantDiscountType.None, capturedRequest.Lines[1].ItemDiscount.Type);
        Assert.Equal(0m, capturedRequest.Lines[1].ItemDiscount.Value);
    }
}
