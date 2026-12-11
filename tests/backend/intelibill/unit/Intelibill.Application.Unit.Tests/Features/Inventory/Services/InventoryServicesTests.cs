using Intelibill.Tests.Fixtures;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Inventory.Commands.AddInventoryBatch;
using Intelibill.Application.Features.Inventory.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Application.Unit.Tests.Common.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Inventory.Services;

public class InventoryServicesTests
{
    [Fact]
    public async Task ItemResolver_WhenNameAndBarcodeResolveDifferentItems_ReturnsIdentityConflict()
    {
        var repo = Substitute.For<IItemRepository>();
        var resolver = new ItemResolver(repo);
        var shopId = Guid.NewGuid();

        var itemByBarcode = Item.Create(shopId, "Rice", "desc", "kg", "111", true, Guid.NewGuid());
        var itemByName = Item.Create(shopId, "Rice", "desc", "kg", "222", true, Guid.NewGuid());

        repo.GetByBarcodeAsync(shopId, "111", Arg.Any<CancellationToken>()).Returns(itemByBarcode);
        repo.GetByNameAsync(shopId, "Rice", Arg.Any<CancellationToken>()).Returns(itemByName);

        var result = await resolver.ResolveAsync(
            shopId,
            "Rice",
            "111",
            "desc",
            "kg",
            Guid.NewGuid(),
            new ItemResolutionContext(),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.ItemIdentityConflict.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task ItemResolver_WhenBarcodeExistsButNameMismatches_ReturnsNameBarcodeMismatch()
    {
        var repo = Substitute.For<IItemRepository>();
        var resolver = new ItemResolver(repo);
        var shopId = Guid.NewGuid();

        var existing = Item.Create(shopId, "Rice", "desc", "kg", "111", true, Guid.NewGuid());
        repo.GetByBarcodeAsync(shopId, "111", Arg.Any<CancellationToken>()).Returns(existing);
        repo.GetByNameAsync(shopId, "Sugar", Arg.Any<CancellationToken>()).Returns((Item?)null);

        var result = await resolver.ResolveAsync(
            shopId,
            "Sugar",
            "111",
            "desc",
            "kg",
            Guid.NewGuid(),
            new ItemResolutionContext(),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.ItemNameBarcodeMismatch.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task SupplierResolver_WhenSupplierFromDifferentShop_ReturnsSupplierNotFound()
    {
        var repo = Substitute.For<ISupplierRepository>();
        var resolver = new SupplierResolver(repo);

        var requestedShopId = Guid.NewGuid();
        var foreignShopId = Guid.NewGuid();
        var supplier = Supplier.Create(
            foreignShopId,
            "Foreign",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        repo.GetByIdAsync(supplier.Id, Arg.Any<CancellationToken>()).Returns(supplier);

        var result = await resolver.ResolveAsync(requestedShopId, supplier.Id, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Supplier.SupplierNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task BatchFactory_WhenActiveBatchWithSameNumberExists_ReturnsBatchNumberAlreadyExists()
    {
        var batchRepo = Substitute.For<IInventoryBatchRepository>();
        var txRepo = Substitute.For<IStockTransactionRepository>();
        var ledgerRepo = Substitute.For<ISupplierLedgerEntryRepository>();
        var factory = new BatchFactory(
            batchRepo,
            txRepo,
            ledgerRepo,
            Substitute.For<IPurchaseReceiptValueRepository>(),
            BusinessTestDoubles.AnyShop(),
            BusinessTestDoubles.RealClock());

        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var supplier = Supplier.Create(
            shopId,
            "Known Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        var existing = InventoryBatch.Create(shopId, itemId, "B-1", 1m, 10m, 15m, 12m, 5m, false, null, null, supplier.Id, actorId).Value;

        batchRepo.GetByBatchNumberAsync(shopId, itemId, "B-1", Arg.Any<CancellationToken>()).Returns(existing);

        var row = CreateBatchRow("B-1", supplier.Id);
        var result = await factory.CreateBatchAsync(shopId, itemId, row, supplier, actorId, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.BatchNumberAlreadyExists.Code, result.FirstError.Code);
        await batchRepo.DidNotReceive().AddAsync(Arg.Any<InventoryBatch>(), Arg.Any<CancellationToken>());
        await txRepo.DidNotReceive().AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await ledgerRepo.DidNotReceive().AddAsync(Arg.Any<SupplierLedgerEntry>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BatchFactory_WhenSupplierNotProvided_AddsSystemSupplierNote()
    {
        var batchRepo = Substitute.For<IInventoryBatchRepository>();
        var txRepo = Substitute.For<IStockTransactionRepository>();
        var ledgerRepo = Substitute.For<ISupplierLedgerEntryRepository>();
        var factory = new BatchFactory(
            batchRepo,
            txRepo,
            ledgerRepo,
            Substitute.For<IPurchaseReceiptValueRepository>(),
            BusinessTestDoubles.AnyShop(),
            BusinessTestDoubles.RealClock());

        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shopId);

        batchRepo.GetByBatchNumberAsync(shopId, itemId, "B-1", Arg.Any<CancellationToken>()).Returns((InventoryBatch?)null);

        var row = CreateBatchRow("B-1", supplierId: null);
        var result = await factory.CreateBatchAsync(shopId, itemId, row, systemSupplier, actorId, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("Receipt with no supplier assigned", result.Value.LedgerEntry!.Notes);
    }

    [Fact]
    public async Task BatchFactory_WhenReceiptValueIsZero_CreatesStockWithoutPayable()
    {
        var batchRepo = Substitute.For<IInventoryBatchRepository>();
        var txRepo = Substitute.For<IStockTransactionRepository>();
        var ledgerRepo = Substitute.For<ISupplierLedgerEntryRepository>();
        var factory = new BatchFactory(
            batchRepo,
            txRepo,
            ledgerRepo,
            Substitute.For<IPurchaseReceiptValueRepository>(),
            BusinessTestDoubles.AnyShop(),
            BusinessTestDoubles.RealClock());

        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shopId);

        batchRepo.GetByBatchNumberAsync(shopId, itemId, "FREE-1", Arg.Any<CancellationToken>()).Returns((InventoryBatch?)null);

        var row = CreateBatchRow("FREE-1", supplierId: null, quantity: 5m, totalPurchaseCost: 0m);
        var result = await factory.CreateBatchAsync(shopId, itemId, row, systemSupplier, Guid.NewGuid(), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Null(result.Value.LedgerEntry);
        Assert.Equal(5m, result.Value.Batch.Quantity);
        Assert.Equal(0m, result.Value.Batch.CostPrice);
        Assert.Equal(5m, result.Value.StockTransaction.Quantity);
        await batchRepo.Received(1).AddAsync(result.Value.Batch, Arg.Any<CancellationToken>());
        await txRepo.Received(1).AddAsync(result.Value.StockTransaction, Arg.Any<CancellationToken>());
        await ledgerRepo.DidNotReceive().AddAsync(Arg.Any<SupplierLedgerEntry>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BatchFactory_WhenExplicitSupplierProvided_LeavesSystemSupplierNoteNull()
    {
        var batchRepo = Substitute.For<IInventoryBatchRepository>();
        var txRepo = Substitute.For<IStockTransactionRepository>();
        var ledgerRepo = Substitute.For<ISupplierLedgerEntryRepository>();
        var factory = new BatchFactory(
            batchRepo,
            txRepo,
            ledgerRepo,
            Substitute.For<IPurchaseReceiptValueRepository>(),
            BusinessTestDoubles.AnyShop(),
            BusinessTestDoubles.RealClock());

        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var supplier = Supplier.Create(
            shopId,
            "Known Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        batchRepo.GetByBatchNumberAsync(shopId, itemId, "B-1", Arg.Any<CancellationToken>()).Returns((InventoryBatch?)null);

        var row = CreateBatchRow("B-1", supplier.Id);
        var result = await factory.CreateBatchAsync(shopId, itemId, row, supplier, actorId, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Null(result.Value.LedgerEntry!.Notes);
    }

    [Fact]
    public async Task BatchFactory_WhenTotalPurchaseCostProvided_StoresPerUnitCostAndLedgerTotal()
    {
        var batchRepo = Substitute.For<IInventoryBatchRepository>();
        var txRepo = Substitute.For<IStockTransactionRepository>();
        var ledgerRepo = Substitute.For<ISupplierLedgerEntryRepository>();
        var factory = new BatchFactory(
            batchRepo,
            txRepo,
            ledgerRepo,
            Substitute.For<IPurchaseReceiptValueRepository>(),
            BusinessTestDoubles.AnyShop(),
            BusinessTestDoubles.RealClock());

        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var supplier = Supplier.Create(
            shopId,
            "Known Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        batchRepo.GetByBatchNumberAsync(shopId, itemId, "PENCIL-BOX", Arg.Any<CancellationToken>()).Returns((InventoryBatch?)null);

        var row = CreateBatchRow("PENCIL-BOX", supplier.Id, quantity: 20m, totalPurchaseCost: 30m, salesPrice: 3m, mrp: 5m);
        var result = await factory.CreateBatchAsync(shopId, itemId, row, supplier, actorId, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(1.50m, result.Value.Batch.CostPrice);
        Assert.Equal(30m, result.Value.LedgerEntry!.Amount);
    }

    [Fact]
    public async Task BatchFactory_WhenPerformedAtHasOffset_CreatesUtcInstant()
    {
        var batchRepo = Substitute.For<IInventoryBatchRepository>();
        var txRepo = Substitute.For<IStockTransactionRepository>();
        var ledgerRepo = Substitute.For<ISupplierLedgerEntryRepository>();
        var factory = new BatchFactory(
            batchRepo,
            txRepo,
            ledgerRepo,
            Substitute.For<IPurchaseReceiptValueRepository>(),
            BusinessTestDoubles.AnyShop(),
            BusinessTestDoubles.RealClock());

        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        var supplier = Supplier.Create(
            shopId,
            "Known Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        var performedAt = new DateTimeOffset(2026, 5, 15, 9, 30, 0, TimeSpan.FromHours(5.5));
        var expectedUtc = performedAt.ToUniversalTime();

        batchRepo.GetByBatchNumberAsync(shopId, itemId, "B-1", Arg.Any<CancellationToken>()).Returns((InventoryBatch?)null);

        var row = CreateBatchRow("B-1", supplier.Id, performedAt);
        var result = await factory.CreateBatchAsync(shopId, itemId, row, supplier, actorId, CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(expectedUtc, result.Value.StockTransaction.PerformedAt);
        Assert.Equal(TimeSpan.Zero, result.Value.StockTransaction.PerformedAt.Offset);
        Assert.Equal(DateOnly.FromDateTime(expectedUtc.UtcDateTime), result.Value.LedgerEntry!.EntryDate);
    }

    [Fact]
    public async Task InventoryUpdater_WhenInventoryMissing_CreatesAndAddsInventory()
    {
        var repo = Substitute.For<IInventoryRepository>();
        var updater = new InventoryUpdater(repo);
        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        repo.GetByItemAsync(shopId, itemId, Arg.Any<CancellationToken>()).Returns((Domain.Entities.Inventory?)null);

        var result = await updater.GetOrUpdateAsync(
            shopId,
            itemId,
            quantityToAdd: 5m,
            actorUserId: actorId,
            context: new InventoryUpdateContext(),
            cancellationToken: CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(5m, result.Value.Quantity);
        await repo.Received(1).AddAsync(Arg.Any<Domain.Entities.Inventory>(), Arg.Any<CancellationToken>());
        repo.DidNotReceive().Update(Arg.Any<Domain.Entities.Inventory>());
    }

    [Fact]
    public async Task InventoryUpdater_WhenInventoryExists_AddsQuantityAndUpdatesInventory()
    {
        var repo = Substitute.For<IInventoryRepository>();
        var updater = new InventoryUpdater(repo);
        var shopId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var actorId = Guid.NewGuid();

        var inventory = Domain.Entities.Inventory.Create(shopId, itemId, 10m, 0m, 0m, actorId).Value;
        repo.GetByItemAsync(shopId, itemId, Arg.Any<CancellationToken>()).Returns(inventory);

        var result = await updater.GetOrUpdateAsync(
            shopId,
            itemId,
            quantityToAdd: 5m,
            actorUserId: actorId,
            context: new InventoryUpdateContext(),
            cancellationToken: CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(15m, result.Value.Quantity);
        repo.Received(1).Update(inventory);
        await repo.DidNotReceive().AddAsync(Arg.Any<Domain.Entities.Inventory>(), Arg.Any<CancellationToken>());
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static AddInventoryBatchRowCommand CreateBatchRow(
        string batchNumber,
        Guid? supplierId,
        DateTimeOffset? performedAt = null,
        decimal quantity = 10m,
        decimal totalPurchaseCost = 800m,
        decimal salesPrice = 100m,
        decimal mrp = 120m) =>
#pragma warning restore IB1004
        new(
            ClientRowId: "row-1",
            ItemName: "Rice",
            Barcode: "111",
            ItemDescription: "desc",
            Uom: "kg",
            BatchNumber: batchNumber,
            Quantity: quantity,
            TotalPurchaseCost: totalPurchaseCost,
            Mrp: mrp,
            SalesPrice: salesPrice,
            TaxRatePercent: 5m,
            TaxIncluded: false,
            PurchaseTaxIncluded: false,
            ExpiryDate: null,
            ManufacturingDate: null,
            SupplierId: supplierId,
            ReferenceNumber: "PO-1",
            Notes: "initial",
            PerformedAt: performedAt,
            HsnCode: null);
}
