using Intelibill.Application.Unit.Tests.Infrastructure;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Unit.Tests.Common.Licensing;
using Intelibill.Application.Features.SupplierReturns.Services;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Inventory.Commands.VoidBatch;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Events;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Update;
using Intelibill.Application.Unit.Tests.Common.Time;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Wolverine;
using DomainInventory = Intelibill.Domain.Entities.Inventory;

namespace Intelibill.Application.Unit.Tests.Features.Inventory.Commands.VoidBatch;

public partial class VoidBatchCommandHandlerTests
{
    [Fact]
    public async Task HandleAsync_WhenInventoryGoesNegative_ReturnsInsufficientStockError()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var itemId = Guid.NewGuid();
        var batch = InventoryBatch.Create(
            shop.Id,
            itemId,
            "B-1",
            10m,
            80m,
            120m,
            110m,
            5m,
            false,
            null,
            null,
            Guid.NewGuid(),
            actor.Id).Value;

        var inventory = DomainInventory.Create(shop.Id, itemId, 5m, 2m, 50m, actor.Id).Value; // Only 5 in inventory, but 10 in batch

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, itemId, Arg.Any<CancellationToken>()).Returns(inventory);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(new VoidBatchCommand(batch.Id, actor.Id, shop.Id, Session: null), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Inventory.InsufficientStock", result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenSaveLosesRowVersionRace_ReturnsConflictWithoutRetrying()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var itemId = Guid.NewGuid();
        var batch = InventoryBatch.Create(
            shop.Id,
            itemId,
            "B-1",
            10m,
            80m,
            120m,
            110m,
            5m,
            false,
            null,
            null,
            Guid.NewGuid(),
            actor.Id).Value;
        var inventory = DomainInventory.Create(shop.Id, itemId, 30m, 2m, 50m, actor.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, itemId, Arg.Any<CancellationToken>()).Returns(inventory);
        _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new DbUpdateConcurrencyException("conflict", (List<IUpdateEntry>)[]));

        var result = await CreateHandler().HandleAsync(
            new VoidBatchCommand(batch.Id, actor.Id, shop.Id, Session: null),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.ConcurrentChange.Code, result.FirstError.Code);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<InventoryBatchVoidedDomainEvent>());
    }

    [Fact]
    public async Task HandleAsync_WhenReceiptWasCorrected_ReversesEffectiveTotalToReceiptSupplierAndWritesReceipt()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var itemId = Guid.NewGuid();
        var receiptSupplierId = Guid.NewGuid();
        // The batch carries no supplier (legacy), but the receipt is owed to one.
        var batch = InventoryBatch.Create(
            shop.Id,
            itemId,
            "B-1",
            3m,
            33.33m,
            120m,
            110m,
            0m,
            false,
            null,
            null,
            Guid.NewGuid(),
            actor.Id).Value;
        var receiptValue = PurchaseReceiptValue.Create(
            shop.Id,
            batch.Id,
            itemId,
            receiptSupplierId,
            3m,
            100m,
            null,
            DateTimeOffset.UtcNow,
            actor.Id).Value;
        receiptValue.ApplyCostCorrection(110m);
        var movement = StockTransaction.Create(
            shop.Id,
            itemId,
            batch.Id,
            StockTransactionType.In,
            3m,
            "GRN-1",
            null,
            DateTimeOffset.UtcNow,
            actor.Id,
            actor.Id).Value;
        var inventory = DomainInventory.Create(shop.Id, itemId, 3m, 0m, 50m, actor.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, itemId, Arg.Any<CancellationToken>()).Returns(inventory);
        _stockTransactionRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns([movement]);
        _purchaseReceiptValueRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns(receiptValue);

        var result = await CreateHandler().HandleAsync(
            new VoidBatchCommand(batch.Id, actor.Id, shop.Id, Session: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(-110m, result.Value.LedgerReversalAmount);
        await _supplierLedgerEntryRepository.Received(1).AddAsync(
            Arg.Is<SupplierLedgerEntry>(
                e => e.EntryType == SupplierLedgerEntryType.Reversal && e.Amount == -110m && e.SupplierId == receiptSupplierId),
            Arg.Any<CancellationToken>());
        _purchaseReceiptValueRepository.Received(1).Update(receiptValue);
    }
    private VoidBatchCommandHandler CreateHandler()
    {
        var clock = BusinessTestDoubles.RealClock();
        return new(
            _userRepository,
            _unitOfWork,
            _messageBus,
            BusinessTestDoubles.AnyShop(),
            _postingPeriods,
            clock,
            _supplierLock, LicenceTestDoubles.ObserveOnly(), Substitute.For<ILiveSessionAuthority>(),
            new BatchVoidSourceReader(
                _inventoryBatchRepository,
                _purchaseReceiptValueRepository,
                _paymentReceiptRepository,
                _inventoryRepository,
                new PurchaseReceiptReversalPolicy(
                    _supplierReturns,
                    _stockTransactionRepository,
                    Substitute.For<IBatchDispositionRepository>())),
            new BatchVoidPoster(
                _inventoryBatchRepository,
                _stockTransactionRepository,
                _supplierLedgerEntryRepository,
                _purchaseReceiptValueRepository,
                _inventoryRepository,
                _reversals,
                clock));
    }

    private static ISupplierReturnMutationLock AcquiringSupplierLock()
    {
        var supplierLock = Substitute.For<ISupplierReturnMutationLock>();
        supplierLock.LockAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        return supplierLock;
    }

    private (User Actor, Shop Shop, InventoryBatch Batch, DomainInventory Inventory, Guid SupplierId) ArrangeVoidableBatch()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        var supplierId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var batch = InventoryBatch.Create(shop.Id, itemId, "B-1", 10m, 80m, 120m, 110m, 5m, false, null, null, supplierId, actor.Id).Value;
        var receipt = StockTransaction.Create(
            shop.Id,
            itemId,
            batch.Id,
            StockTransactionType.In,
            10m,
            "GRN-1",
            null,
            DateTimeOffset.UtcNow,
            actor.Id,
            actor.Id).Value;
        var inventory = DomainInventory.Create(shop.Id, itemId, 30m, 2m, 50m, actor.Id).Value;
        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _inventoryRepository.GetByItemAsync(shop.Id, itemId, Arg.Any<CancellationToken>()).Returns(inventory);
        _stockTransactionRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns([receipt]);
        return (actor, shop, batch, inventory, supplierId);
    }

    [Fact]
    public async Task HandleAsync_TakesTheSupplierLock_BeforeItWrites()
    {
        var x = ArrangeVoidableBatch();

        var result = await CreateHandler().HandleAsync(
            new VoidBatchCommand(x.Batch.Id, x.Actor.Id, x.Shop.Id, Session: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _supplierLock.LockAsync(x.Shop.Id, x.SupplierId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
            _inventoryBatchRepository.Update(x.Batch);
            _inventoryRepository.Update(x.Inventory);
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_SupplierLockHeldPastItsBudget_IsBusyAndWritesNothing()
    {
        var x = ArrangeVoidableBatch();
        _supplierLock.LockAsync(x.Shop.Id, x.SupplierId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.TimedOut);

        var result = await CreateHandler().HandleAsync(
            new VoidBatchCommand(x.Batch.Id, x.Actor.Id, x.Shop.Id, Session: null),
            CancellationToken.None);

        Assert.Equal(Errors.PurchaseReceipt.Busy.Code, result.FirstError.Code);
        Assert.Equal(ErrorOr.ErrorType.Conflict, result.FirstError.Type);
        Assert.False(x.Batch.IsVoided);
        Assert.Equal(30m, x.Inventory.Quantity);
        _inventoryBatchRepository.DidNotReceive().Update(Arg.Any<InventoryBatch>());
        await _supplierLedgerEntryRepository.DidNotReceive().AddAsync(Arg.Any<SupplierLedgerEntry>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<InventoryBatchVoidedDomainEvent>());
    }

    [Fact]
    public async Task ClosedPeriod_RefusesVoid_AndPublishesNothing()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));
        var batch = InventoryBatch.Create(
            shop.Id,
            Guid.NewGuid(),
            "B-1",
            10m,
            80m,
            120m,
            110m,
            5m,
            false,
            null,
            null,
            Guid.NewGuid(),
            actor.Id).Value;
        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _postingPeriods.AuthorizeForWriteAsync(shop.Id, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr.ErrorOr<PostingPeriodLease>>(Errors.PostingPeriod.Closed(new DateOnly(2026, 7, 1))));

        var result = await CreateHandler().HandleAsync(
            new VoidBatchCommand(batch.Id, actor.Id, shop.Id, Session: null),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("PostingPeriod.Closed", result.FirstError.Code);
        Assert.False(batch.IsVoided);
        await _inventoryBatchRepository.DidNotReceive().GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<InventoryBatchVoidedDomainEvent>());
    }
}
