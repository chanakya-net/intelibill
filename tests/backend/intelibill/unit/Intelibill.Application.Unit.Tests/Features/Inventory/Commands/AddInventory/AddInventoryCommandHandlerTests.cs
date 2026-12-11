using Intelibill.Tests.Fixtures;
using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Features.Inventory.Services;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Inventory.Commands.AddInventory;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Update;
using Intelibill.Application.Unit.Tests.Common.Time;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DomainInventory = Intelibill.Domain.Entities.Inventory;

namespace Intelibill.Application.Unit.Tests.Features.Inventory.Commands.AddInventory;

public partial class AddInventoryCommandHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly ISupplierRepository _supplierRepository = Substitute.For<ISupplierRepository>();
    private readonly IItemRepository _itemRepository = Substitute.For<IItemRepository>();
    private readonly IInventoryBatchRepository _inventoryBatchRepository = Substitute.For<IInventoryBatchRepository>();
    private readonly IStockTransactionRepository _stockTransactionRepository = Substitute.For<IStockTransactionRepository>();
    private readonly ISupplierLedgerEntryRepository _supplierLedgerEntryRepository = Substitute.For<ISupplierLedgerEntryRepository>();
    private readonly IPurchaseReceiptValueRepository _purchaseReceiptValueRepository = Substitute.For<IPurchaseReceiptValueRepository>();
    private readonly IInventoryRepository _inventoryRepository = Substitute.For<IInventoryRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>().ClassifiesFailuresLikeEf();

    [Fact]
    public async Task HandleAsync_WhenStaffRole_ReturnsForbidden()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("staff@test.com", "hash", "Staff", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Staff, true));

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.UserIsNotOwnerOrManager.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenNameAndBarcodeMapToDifferentItems_ReturnsValidationError()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var barcodeItem = Item.Create(shop.Id, "Rice", null, "kg", "111", true, actor.Id);
        var nameItem = Item.Create(shop.Id, "Rice", null, "kg", "222", true, actor.Id);

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns(barcodeItem);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(nameItem);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.ItemIdentityConflict.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task HandleAsync_WhenNewItemAndBatch_CreatesAllRecords()
#pragma warning restore CA1506
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _inventoryRepository.GetByItemAsync(shop.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((DomainInventory?)null);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, Arg.Any<Guid>(), "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var supplierId = Guid.NewGuid();
        var knownSupplier = Supplier.Create(
            shop.Id,
            "Known Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        _supplierRepository.GetByIdAsync(supplierId, Arg.Any<CancellationToken>())
            .Returns(knownSupplier);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id, supplierId), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(10m, result.Value.BatchQuantity);
        Assert.Equal(10m, result.Value.TotalQuantity);
        Assert.Equal(knownSupplier.Id, result.Value.SupplierId);

        await _itemRepository.Received(1).AddAsync(Arg.Any<Item>(), Arg.Any<CancellationToken>());
        await _inventoryBatchRepository.Received(1).AddAsync(Arg.Is<InventoryBatch>(b =>
            b.SupplierId == knownSupplier.Id &&
            b.OriginalQuantity == 10m &&
            b.Quantity == 10m &&
            !b.IsVoided), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.Received(
            1).AddAsync(
                Arg.Is<StockTransaction>(t => t.TransactionType == StockTransactionType.In && t.Quantity == 10m),
                Arg.Any<CancellationToken>());
        await _supplierLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<SupplierLedgerEntry>(e =>
                e.EntryType == SupplierLedgerEntryType.GoodsReceived
                && e.BatchId.HasValue
                && e.SupplierId == knownSupplier.Id
                && e.Amount == 800m),
            Arg.Any<CancellationToken>());
        await _inventoryRepository.Received(1).AddAsync(Arg.Any<DomainInventory>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());

        await _itemRepository.Received(1).AddAsync(
            Arg.Is<Item>(i => i.DefaultTaxRatePercent == 5m && i.DefaultTaxIncluded == false),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenTotalPurchaseCostProvided_StoresPerUnitBatchCostAndLedgerTotal()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _inventoryRepository.GetByItemAsync(shop.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((DomainInventory?)null);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, Arg.Any<Guid>(), "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(
            CreateCommand(actor.Id, shop.Id, quantity: 20m, totalPurchaseCost: 30m, salesPrice: 3m, mrp: 5m),
            CancellationToken.None);

        Assert.False(result.IsError);

        await _inventoryBatchRepository.Received(1).AddAsync(
            Arg.Is<InventoryBatch>(b =>
                b.Quantity == 20m
                && b.CostPrice == 1.50m
                && b.SalesPrice == 3m),
            Arg.Any<CancellationToken>());
        await _supplierLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<SupplierLedgerEntry>(e => e.Amount == 30m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenReceiptIsFree_ReceivesStockWithoutPayable()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _inventoryRepository.GetByItemAsync(shop.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((DomainInventory?)null);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, Arg.Any<Guid>(), "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var result = await CreateHandler().HandleAsync(
            CreateCommand(actor.Id, shop.Id, quantity: 5m, totalPurchaseCost: 0m, salesPrice: 3m, mrp: 5m),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(5m, result.Value.BatchQuantity);
        await _inventoryBatchRepository.Received(1).AddAsync(
            Arg.Is<InventoryBatch>(b => b.Quantity == 5m && b.CostPrice == 0m),
            Arg.Any<CancellationToken>());
        await _supplierLedgerEntryRepository.DidNotReceive().AddAsync(Arg.Any<SupplierLedgerEntry>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenExistingItem_UpdatesTaxDefaults()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var existingItem = Item.Create(shop.Id, "Rice", "Desc", "kg", "111", true, actor.Id);
        existingItem.UpdateTaxDefaults("1001", 12m, true);

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns(existingItem);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(existingItem);
        _inventoryRepository.GetByItemAsync(shop.Id, existingItem.Id, Arg.Any<CancellationToken>())
            .Returns((DomainInventory?)null);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, existingItem.Id, "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id, hsnCode: "2002"), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("2002", existingItem.HsnCode);
        Assert.Equal(5m, existingItem.DefaultTaxRatePercent);
        Assert.False(existingItem.DefaultTaxIncluded);
        _itemRepository.Received(1).Update(existingItem);
    }

    [Fact]
    public async Task HandleAsync_WhenPerformedAtHasOffset_StoresUtcInstant()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        // 00:30 on 15 May in the shop zone is still 14 May in UTC: the ledger follows the shop day.
        var performedAt = new DateTimeOffset(2026, 5, 15, 0, 30, 0, TimeSpan.FromHours(5.5));
        var expectedUtc = performedAt.ToUniversalTime();

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _inventoryRepository.GetByItemAsync(shop.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((DomainInventory?)null);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, Arg.Any<Guid>(), "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id, performedAt: performedAt), CancellationToken.None);

        Assert.False(result.IsError);
        await _stockTransactionRepository.Received(1).AddAsync(
            Arg.Is<StockTransaction>(t => t.PerformedAt == expectedUtc && t.PerformedAt.Offset == TimeSpan.Zero),
            Arg.Any<CancellationToken>());
        await _supplierLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<SupplierLedgerEntry>(e => e.EntryDate == new DateOnly(2026, 5, 15)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenExistingActiveBatch_ReturnsConflict()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("manager@test.com", "hash", "Manager", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Manager, true));

        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, actor.Id);

        var batch = InventoryBatch.Create(
            shop.Id,
            item.Id,
            "B-1",
            quantity: 5m,
            costPrice: 80m,
            mrp: 120m,
            salesPrice: 110m,
            taxRatePercent: 5m,
            taxIncluded: false,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            createdBy: actor.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns(item);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(item);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, item.Id, "B-1", Arg.Any<CancellationToken>()).Returns(batch);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.BatchNumberAlreadyExists.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenExistingVoidedBatch_CreatesNewBatch()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("manager@test.com", "hash", "Manager", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Manager, true));

        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, actor.Id);

        var batch = InventoryBatch.Create(
            shop.Id,
            item.Id,
            "B-1",
            quantity: 5m,
            costPrice: 80m,
            mrp: 120m,
            salesPrice: 110m,
            taxRatePercent: 5m,
            taxIncluded: false,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: null,
            createdBy: actor.Id).Value;
        batch.Void(actor.Id);

        var inventory = DomainInventory.Create(shop.Id, item.Id, quantity: 20m, reorderLevel: 2m, maxLevel: 50m, createdBy: actor.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns(item);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(item);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, item.Id, "B-1", Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, item.Id, Arg.Any<CancellationToken>()).Returns(inventory);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(10m, result.Value.BatchQuantity);
        Assert.Equal(30m, result.Value.TotalQuantity);

        await _inventoryBatchRepository.Received(
            1).AddAsync(Arg.Is<InventoryBatch>(b => b.BatchNumber == "B-1" && !b.IsVoided), Arg.Any<CancellationToken>());
        _inventoryRepository.Received(1).Update(Arg.Is<DomainInventory>(i => i.Quantity == 30m));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private readonly IPostingPeriodPolicy _postingPeriods = Substitute.For<IPostingPeriodPolicy>();
}
