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
    [Fact]
    public async Task HandleAsync_WhenSupplierMissingInRequest_UsesSystemSupplierAndReceiptNote()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shop.Id);

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _supplierRepository.GetSystemByShopIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns(systemSupplier);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _inventoryRepository.GetByItemAsync(shop.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((DomainInventory?)null);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, Arg.Any<Guid>(), "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id, supplierId: null), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(systemSupplier.Id, result.Value.SupplierId);

        await _supplierLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<SupplierLedgerEntry>(e =>
                e.SupplierId == systemSupplier.Id
                && e.EntryType == SupplierLedgerEntryType.GoodsReceived
                && e.Notes == "Receipt with no supplier assigned"
                && e.BatchId.HasValue),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenSystemSupplierMissing_ReturnsSystemSupplierNotFound()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _supplierRepository.GetSystemByShopIdAsync(shop.Id, Arg.Any<CancellationToken>()).Returns((Supplier?)null);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, Arg.Any<Guid>(), "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id, supplierId: null), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Supplier.SystemSupplierNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenConcurrencyConflictOnFirstAttempt_RetriesAndSucceeds()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, actor.Id);

        // First attempt sees qty=10, second attempt (after simulated reload) sees qty=12
        var inventory1 = DomainInventory.Create(shop.Id, item.Id, 10m, 0m, 0m, actor.Id).Value;
        var inventory2 = DomainInventory.Create(shop.Id, item.Id, 12m, 0m, 0m, actor.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns(item);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(item);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, item.Id, "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);
        _inventoryRepository.GetByItemAsync(shop.Id, item.Id, Arg.Any<CancellationToken>())
            .Returns(inventory1, inventory2);

        // First SaveChanges throws concurrency; second succeeds
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<int>(new DbUpdateConcurrencyException("conflict", (List<IUpdateEntry>)[])),
                _ => Task.FromResult(1));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id), CancellationToken.None);

        Assert.False(result.IsError);
        // inventory2 (qty=12) + command qty (10) = 22
        Assert.Equal(22m, result.Value.TotalQuantity);

        // Batch/stock tx/ledger added exactly once — not repeated on retry
        await _inventoryBatchRepository.Received(1).AddAsync(Arg.Any<InventoryBatch>(), Arg.Any<CancellationToken>());
        await _stockTransactionRepository.Received(1).AddAsync(Arg.Any<StockTransaction>(), Arg.Any<CancellationToken>());
        await _supplierLedgerEntryRepository.Received(1).AddAsync(Arg.Any<SupplierLedgerEntry>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(2).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenConcurrencyExhaustsAllRetries_ReturnsUpdateConflictError()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, actor.Id);

        var inventory = DomainInventory.Create(shop.Id, item.Id, 10m, 0m, 0m, actor.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns(item);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(item);
        _inventoryBatchRepository.GetByBatchNumberAsync(shop.Id, item.Id, "B-1", Arg.Any<CancellationToken>())
            .Returns((InventoryBatch?)null);
        _inventoryRepository.GetByItemAsync(shop.Id, item.Id, Arg.Any<CancellationToken>()).Returns(inventory);

        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new DbUpdateConcurrencyException("conflict", (List<IUpdateEntry>)[]));

        var handler = CreateHandler();
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Inventory.UpdateConflict", result.FirstError.Code);

        await _unitOfWork.Received(3).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenSingleRequest_CompletesInOneAttempt()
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
        var result = await handler.HandleAsync(CreateCommand(actor.Id, shop.Id), CancellationToken.None);

        Assert.False(result.IsError);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _purchaseReceiptValueRepository.Received(1).AddAsync(
            Arg.Is<PurchaseReceiptValue>(
                r => r.InventoryBatchId == result.Value.InventoryBatchId && r.OriginalTotalCost == r.EffectiveTotalCost),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenFractionOfWholeUnitItem_ReturnsQuantityPrecisionExceeded()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        var existing = Item.Create(shop.Id, "Rice", "d", "PCS", "111", true, actor.Id);
        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns(existing);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(existing);

        var result = await CreateHandler().HandleAsync(CreateCommand(actor.Id, shop.Id, quantity: 2.5m), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Inventory.QuantityPrecisionExceeded", result.FirstError.Code);
        await _inventoryBatchRepository.DidNotReceive().AddAsync(Arg.Any<InventoryBatch>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenFractionOfKgIntoNewItem_Succeeds()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _itemRepository.GetByBarcodeAsync(shop.Id, "111", Arg.Any<CancellationToken>()).Returns((Item?)null);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns((Item?)null);

        var result = await CreateHandler().HandleAsync(CreateCommand(actor.Id, shop.Id, quantity: 2.5m), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(2.5m, result.Value.BatchQuantity);
    }
    private AddInventoryCommandHandler CreateHandler() =>
        new(
            _userRepository,
            _inventoryRepository,
            _unitOfWork,
            BusinessTestDoubles.AnyShop(),
            _postingPeriods,
            BusinessTestDoubles.RealClock(),
            ExpiryTestDoubles.Fence(),
            IntakeAccess(),
            new ReceiptIntakeResolver(_supplierRepository, _itemRepository, _inventoryBatchRepository, ExpiryTestDoubles.Dates()),
            new ReceiptStockAndPayablePoster(
                _inventoryBatchRepository,
                _stockTransactionRepository,
                _supplierLedgerEntryRepository,
                _purchaseReceiptValueRepository,
                BusinessTestDoubles.RealClock()));

    private static StockIntakeAccess IntakeAccess()
    {
        var shops = BusinessTestDoubles.AnyShop();
        shops.GetActiveRoleAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ShopRole.Owner);
        var sessions = Substitute.For<ILiveSessionAuthority>();
        sessions.IsValidAsync(Arg.Any<SessionClaims>(), Arg.Any<CancellationToken>()).Returns(true);
        var fence = Substitute.For<IShopLicenceFence>();
        fence.EnterAsync(Arg.Any<Guid>(), LicenceAction.NewTrading, Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<ErrorOr.ErrorOr<ShopLicenceLease>>(
                    new ShopLicenceLease(Guid.Empty, null, null, null, new(LicenceOutcome.Allowed, false))));
        return new(shops, sessions, fence);
    }

    private void SetupSystemSupplierLookup()
    {
        _supplierRepository.GetSystemByShopIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Supplier.CreateUnknownSystemSupplier(callInfo.Arg<Guid>()));
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static AddInventoryCommand CreateCommand(
        Guid actorId,
        Guid shopId,
        Guid? supplierId = null,
        DateTimeOffset? performedAt = null,
        string? hsnCode = null,
        decimal quantity = 10m,
        decimal totalPurchaseCost = 800m,
        decimal salesPrice = 110m,
        decimal mrp = 120m) =>
#pragma warning restore IB1004
        new(
            actorId,
            shopId,
            ItemName: "Rice",
            Barcode: "111",
            ItemDescription: "Sona masuri",
            HsnCode: hsnCode,
            Uom: "kg",
            BatchNumber: "B-1",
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
            ReferenceNumber: "PO-123",
            Notes: "Initial stock",
            PerformedAt: performedAt,
            Session: new(actorId, Guid.NewGuid(), 1, 1, shopId, null));

    [Fact]
    public async Task ClosedPeriod_RefusesIntake_OnTheBusinessDateOfItsPerformedTime()
    {
        SetupSystemSupplierLookup();
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        // 2026-05-31 20:00 UTC is 1 June 01:30 in Asia/Kolkata.
        _postingPeriods.AuthorizeForWriteAsync(shop.Id, new DateOnly(2026, 6, 1), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr.ErrorOr<PostingPeriodLease>>(Errors.PostingPeriod.Closed(new DateOnly(2026, 6, 1))));

        var result = await CreateHandler().HandleAsync(
            CreateCommand(actor.Id, shop.Id, performedAt: new DateTimeOffset(2026, 5, 31, 20, 0, 0, TimeSpan.Zero)),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("PostingPeriod.Closed", result.FirstError.Code);
        await _inventoryBatchRepository.DidNotReceive().AddAsync(Arg.Any<InventoryBatch>(), Arg.Any<CancellationToken>());
        await _supplierLedgerEntryRepository.DidNotReceive().AddAsync(Arg.Any<SupplierLedgerEntry>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().CommitTransactionAsync(Arg.Any<CancellationToken>());
    }
}
