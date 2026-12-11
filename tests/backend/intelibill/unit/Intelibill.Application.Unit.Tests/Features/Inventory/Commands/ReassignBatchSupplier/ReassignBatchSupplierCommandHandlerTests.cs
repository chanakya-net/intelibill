using Intelibill.Tests.Fixtures;
using Intelibill.Application.Unit.Tests.Common.Licensing;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.SupplierReturns.Services;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Inventory.Commands.ReassignBatchSupplier;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Unit.Tests.Common.Time;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Inventory.Commands.ReassignBatchSupplier;

public class ReassignBatchSupplierCommandHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IInventoryBatchRepository _inventoryBatchRepository = Substitute.For<IInventoryBatchRepository>();
    private readonly ISupplierLedgerEntryRepository _supplierLedgerEntryRepository = Substitute.For<ISupplierLedgerEntryRepository>();
    private readonly ISupplierRepository _supplierRepository = Substitute.For<ISupplierRepository>();
    private readonly IPurchaseReceiptValueRepository _purchaseReceiptValueRepository = Substitute.For<IPurchaseReceiptValueRepository>();
    private readonly IPaymentReceiptRepository _paymentReceiptRepository = Substitute.For<IPaymentReceiptRepository>();
    private readonly IPostingPeriodPolicy _postingPeriods = Substitute.For<IPostingPeriodPolicy>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();

    [Fact]
    public async Task HandleAsync_WhenOwnerAndSystemSupplier_ReassignsBatchAndLedger()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shop.Id);
        var realSupplier = Supplier.Create(
            shop.Id,
            "Real Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, owner.Id);
        var batch = InventoryBatch.Create(
            shop.Id,
            item.Id,
            "B-1",
            5m,
            10m,
            15m,
            14m,
            5m,
            false,
            null,
            null,
            systemSupplier.Id,
            owner.Id).Value;
        var entry = SupplierLedgerEntry.Create(
            shop.Id,
            systemSupplier.Id,
            batch.Id,
            SupplierLedgerEntryType.GoodsReceived,
            50m,
            DateOnly.FromDateTime(DateTime.UtcNow),
            null,
            owner.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _supplierLedgerEntryRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns(new[] { entry });
        _supplierRepository.GetByIdAsync(systemSupplier.Id, Arg.Any<CancellationToken>()).Returns(systemSupplier);
        _supplierRepository.GetByIdAsync(realSupplier.Id, Arg.Any<CancellationToken>()).Returns(realSupplier);

        var handler = CreateHandler();

        var result = await handler.HandleAsync(
            new ReassignBatchSupplierCommand(owner.Id, shop.Id, batch.Id, realSupplier.Id, Session: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(realSupplier.Id, batch.SupplierId);
        _supplierLedgerEntryRepository.Received(1).Update(Arg.Is<SupplierLedgerEntry>(e => e.SupplierId == realSupplier.Id));
        _inventoryBatchRepository.Received(1).Update(Arg.Is<InventoryBatch>(b => b.SupplierId == realSupplier.Id));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_MovesCostAdjustmentsAndReceiptValueWithTheReceipt()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shop.Id);
        var realSupplier = Supplier.Create(
            shop.Id,
            "Real Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        var batch = InventoryBatch.Create(
            shop.Id,
            Guid.NewGuid(),
            "B-1",
            5m,
            10m,
            15m,
            14m,
            5m,
            false,
            null,
            null,
            systemSupplier.Id,
            owner.Id).Value;
        var goods = SupplierLedgerEntry.Create(
            shop.Id,
            systemSupplier.Id,
            batch.Id,
            SupplierLedgerEntryType.GoodsReceived,
            50m,
            DateOnly.FromDateTime(DateTime.UtcNow),
            null,
            owner.Id).Value;
        var correction = SupplierLedgerEntry.Create(
            shop.Id,
            systemSupplier.Id,
            batch.Id,
            SupplierLedgerEntryType.CostAdjusted,
            5m,
            DateOnly.FromDateTime(DateTime.UtcNow),
            null,
            owner.Id).Value;
        var receiptValue = PurchaseReceiptValue.Create(
            shop.Id,
            batch.Id,
            batch.ItemId,
            systemSupplier.Id,
            5m,
            50m,
            null,
            DateTimeOffset.UtcNow,
            owner.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _supplierLedgerEntryRepository.GetByBatchAsync(
            shop.Id,
            batch.Id,
            Arg.Any<CancellationToken>()).Returns(new[] { goods, correction });
        _purchaseReceiptValueRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns(receiptValue);
        _supplierRepository.GetByIdAsync(systemSupplier.Id, Arg.Any<CancellationToken>()).Returns(systemSupplier);
        _supplierRepository.GetByIdAsync(realSupplier.Id, Arg.Any<CancellationToken>()).Returns(realSupplier);

        var result = await CreateHandler().HandleAsync(
            new ReassignBatchSupplierCommand(owner.Id, shop.Id, batch.Id, realSupplier.Id, Session: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(realSupplier.Id, goods.SupplierId);
        Assert.Equal(realSupplier.Id, correction.SupplierId);
        Assert.Equal(realSupplier.Id, receiptValue.SupplierId);
        _purchaseReceiptValueRepository.Received(1).Update(receiptValue);
    }

    [Fact]
    public async Task HandleAsync_WhenBatchVoided_IsRefused()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));
        var batch = InventoryBatch.Create(
            shop.Id,
            Guid.NewGuid(),
            "B-1",
            5m,
            10m,
            15m,
            14m,
            5m,
            false,
            null,
            null,
            Guid.NewGuid(),
            owner.Id).Value;
        batch.Void(owner.Id);
        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);

        var result = await CreateHandler().HandleAsync(
            new ReassignBatchSupplierCommand(owner.Id, shop.Id, batch.Id, Guid.NewGuid(), Session: null),
            CancellationToken.None);

        Assert.Equal(Errors.Inventory.BatchAlreadyVoided.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private ReassignBatchSupplierCommandHandler CreateHandler() =>
        new(_userRepository, _inventoryBatchRepository, _purchaseReceiptValueRepository, _paymentReceiptRepository,
            BusinessTestDoubles.AnyShop(),
            _postingPeriods,
            BusinessTestDoubles.RealClock(),
            _unitOfWork,
            _supplierLock,
            LicenceTestDoubles.ObserveOnly(),
            Substitute.For<ILiveSessionAuthority>(),
            new BatchSupplierLedgerReassigner(_supplierLedgerEntryRepository, _supplierRepository));

    private readonly ISupplierReturnMutationLock _supplierLock = AcquiringSupplierLock();

    private static ISupplierReturnMutationLock AcquiringSupplierLock()
    {
        var supplierLock = Substitute.For<ISupplierReturnMutationLock>();
        supplierLock.LockAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.Acquired);
        return supplierLock;
    }

    private (User Owner, Shop Shop, Supplier Placeholder, Supplier Target, InventoryBatch Batch, PurchaseReceiptValue Receipt) ArrangeReceiptUnderPlaceholder()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));
        var placeholder = Supplier.CreateUnknownSystemSupplier(shop.Id);
        var target = Supplier.Create(
            shop.Id,
            "Real Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        var batch = InventoryBatch.Create(
            shop.Id,
            Guid.NewGuid(),
            "B-1",
            5m,
            10m,
            15m,
            14m,
            5m,
            false,
            null,
            null,
            placeholder.Id,
            owner.Id).Value;
        var goods = SupplierLedgerEntry.Create(
            shop.Id,
            placeholder.Id,
            batch.Id,
            SupplierLedgerEntryType.GoodsReceived,
            50m,
            DateOnly.FromDateTime(DateTime.UtcNow),
            null,
            owner.Id).Value;
        var receipt = PurchaseReceiptValue.Create(
            shop.Id,
            batch.Id,
            batch.ItemId,
            placeholder.Id,
            5m,
            50m,
            null,
            DateTimeOffset.UtcNow,
            owner.Id).Value;
        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _supplierLedgerEntryRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns(new[] { goods });
        _purchaseReceiptValueRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns(receipt);
        _supplierRepository.GetByIdAsync(placeholder.Id, Arg.Any<CancellationToken>()).Returns(placeholder);
        _supplierRepository.GetByIdAsync(target.Id, Arg.Any<CancellationToken>()).Returns(target);
        return (owner, shop, placeholder, target, batch, receipt);
    }

    [Fact]
    public async Task HandleAsync_TakesTheReceiptsCurrentSupplierLock_BeforeItWrites()
    {
        var x = ArrangeReceiptUnderPlaceholder();

        var result = await CreateHandler().HandleAsync(
            new ReassignBatchSupplierCommand(x.Owner.Id, x.Shop.Id, x.Batch.Id, x.Target.Id, Session: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Received.InOrder(() =>
        {
            _supplierLock.LockAsync(x.Shop.Id, x.Placeholder.Id, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
            _purchaseReceiptValueRepository.Update(x.Receipt);
            _inventoryBatchRepository.Update(x.Batch);
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task HandleAsync_SupplierLockHeldPastItsBudget_IsBusyAndMovesNothing()
    {
        var x = ArrangeReceiptUnderPlaceholder();
        _supplierLock.LockAsync(x.Shop.Id, x.Placeholder.Id, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(RowLockOutcome.TimedOut);

        var result = await CreateHandler().HandleAsync(
            new ReassignBatchSupplierCommand(x.Owner.Id, x.Shop.Id, x.Batch.Id, x.Target.Id, Session: null),
            CancellationToken.None);

        Assert.Equal(Errors.PurchaseReceipt.Busy.Code, result.FirstError.Code);
        Assert.Equal(ErrorOr.ErrorType.Conflict, result.FirstError.Type);
        Assert.Equal(x.Placeholder.Id, x.Batch.SupplierId);
        Assert.Equal(x.Placeholder.Id, x.Receipt.SupplierId);
        _supplierLedgerEntryRepository.DidNotReceive().Update(Arg.Any<SupplierLedgerEntry>());
        _inventoryBatchRepository.DidNotReceive().Update(Arg.Any<InventoryBatch>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_BatchWithoutAReceiptRow_TakesNoSupplierLock()
    {
        var x = ArrangeReceiptUnderPlaceholder();
        _purchaseReceiptValueRepository.GetByBatchAsync(
            x.Shop.Id,
            x.Batch.Id,
            Arg.Any<CancellationToken>()).Returns((PurchaseReceiptValue?)null);

        var result = await CreateHandler().HandleAsync(
            new ReassignBatchSupplierCommand(x.Owner.Id, x.Shop.Id, x.Batch.Id, x.Target.Id, Session: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        await _supplierLock.DidNotReceive().LockAsync(
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenFreeReceiptHasNoPayable_ReassignsBatchOnly()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shop.Id);
        var realSupplier = Supplier.Create(
            shop.Id,
            "Real Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, owner.Id);
        var batch = InventoryBatch.Create(
            shop.Id,
            item.Id,
            "FREE-1",
            5m,
            0m,
            15m,
            14m,
            5m,
            false,
            null,
            null,
            systemSupplier.Id,
            owner.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _supplierLedgerEntryRepository.GetByBatchAsync(
            shop.Id,
            batch.Id,
            Arg.Any<CancellationToken>()).Returns(Array.Empty<SupplierLedgerEntry>());
        _supplierRepository.GetByIdAsync(systemSupplier.Id, Arg.Any<CancellationToken>()).Returns(systemSupplier);
        _supplierRepository.GetByIdAsync(realSupplier.Id, Arg.Any<CancellationToken>()).Returns(realSupplier);

        var handler = CreateHandler();

        var result = await handler.HandleAsync(
            new ReassignBatchSupplierCommand(owner.Id, shop.Id, batch.Id, realSupplier.Id, Session: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(realSupplier.Id, batch.SupplierId);
        _supplierLedgerEntryRepository.DidNotReceive().Update(Arg.Any<SupplierLedgerEntry>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenPricedBatchHasNoPayable_ReturnsLedgerEntryInvalid()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shop.Id);
        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, owner.Id);
        var batch = InventoryBatch.Create(
            shop.Id,
            item.Id,
            "B-1",
            5m,
            10m,
            15m,
            14m,
            5m,
            false,
            null,
            null,
            systemSupplier.Id,
            owner.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _supplierLedgerEntryRepository.GetByBatchAsync(
            shop.Id,
            batch.Id,
            Arg.Any<CancellationToken>()).Returns(Array.Empty<SupplierLedgerEntry>());

        var handler = CreateHandler();

        var result = await handler.HandleAsync(
            new ReassignBatchSupplierCommand(owner.Id, shop.Id, batch.Id, Guid.NewGuid(), Session: null),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Inventory.SupplierLedgerEntryInvalid.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenCurrentSupplierReal_ReturnsCannotReassignFromRealSupplier()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var supplier = Supplier.Create(
            shop.Id,
            "Real Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        var newSupplier = Supplier.Create(
            shop.Id,
            "Real Supplier 2",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        var item = Item.Create(shop.Id, "Rice", null, "kg", "111", true, owner.Id);
        var batch = InventoryBatch.Create(shop.Id, item.Id, "B-1", 5m, 10m, 15m, 14m, 5m, false, null, null, supplier.Id, owner.Id).Value;
        var entry = SupplierLedgerEntry.Create(
            shop.Id,
            supplier.Id,
            batch.Id,
            SupplierLedgerEntryType.GoodsReceived,
            50m,
            DateOnly.FromDateTime(DateTime.UtcNow),
            null,
            owner.Id).Value;

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _supplierLedgerEntryRepository.GetByBatchAsync(shop.Id, batch.Id, Arg.Any<CancellationToken>()).Returns(new[] { entry });
        _supplierRepository.GetByIdAsync(supplier.Id, Arg.Any<CancellationToken>()).Returns(supplier);
        _supplierRepository.GetByIdAsync(newSupplier.Id, Arg.Any<CancellationToken>()).Returns(newSupplier);

        var handler = CreateHandler();

        var result = await handler.HandleAsync(
            new ReassignBatchSupplierCommand(owner.Id, shop.Id, batch.Id, newSupplier.Id, Session: null),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Supplier.CannotReassignFromRealSupplier.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenActorNotOwner_ReturnsUserIsNotOwner()
    {
        var manager = User.CreateWithEmail("manager@test.com", "hash", "Manager", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        manager.AddShopMembership(ShopMembership.Create(shop.Id, manager.Id, ShopRole.Manager, true));

        _userRepository.GetByIdWithDetailsAsync(manager.Id, Arg.Any<CancellationToken>()).Returns(manager);

        var handler = CreateHandler();

        var result = await handler.HandleAsync(
            new ReassignBatchSupplierCommand(manager.Id, shop.Id, Guid.NewGuid(), Guid.NewGuid(), Session: null),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Supplier.UserIsNotOwner.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenAPostedEntryMonthIsClosed_ChangesNothing()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));
        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shop.Id);
        var realSupplier = Supplier.Create(
            shop.Id,
            "Real Supplier",
            null,
            null,
            new(null, null, null),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        var batch = InventoryBatch.Create(
            shop.Id,
            Guid.NewGuid(),
            "B-1",
            5m,
            10m,
            15m,
            14m,
            5m,
            false,
            null,
            null,
            systemSupplier.Id,
            owner.Id).Value;
        var goods = SupplierLedgerEntry.Create(
            shop.Id,
            systemSupplier.Id,
            batch.Id,
            SupplierLedgerEntryType.GoodsReceived,
            50m,
            new DateOnly(2026, 6, 10),
            null,
            owner.Id).Value;
        var correction = SupplierLedgerEntry.Create(
            shop.Id,
            systemSupplier.Id,
            batch.Id,
            SupplierLedgerEntryType.CostAdjusted,
            5m,
            new DateOnly(2026, 7, 2),
            null,
            owner.Id).Value;
        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _inventoryBatchRepository.GetByIdAsync(batch.Id, Arg.Any<CancellationToken>()).Returns(batch);
        _supplierLedgerEntryRepository.GetByBatchAsync(
            shop.Id,
            batch.Id,
            Arg.Any<CancellationToken>()).Returns(new[] { goods, correction });
        _supplierRepository.GetByIdAsync(systemSupplier.Id, Arg.Any<CancellationToken>()).Returns(systemSupplier);
        _supplierRepository.GetByIdAsync(realSupplier.Id, Arg.Any<CancellationToken>()).Returns(realSupplier);
        _postingPeriods.AuthorizeForWriteAsync(
                shop.Id,
                Arg.Is<IReadOnlyCollection<DateOnly>>(
                    d => d.Contains(new DateOnly(2026, 6, 10)) && d.Contains(new DateOnly(2026, 7, 2)) && d.Count == 3),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ErrorOr.ErrorOr<IReadOnlyList<PostingPeriodLease>>>(
                Errors.PostingPeriod.Closed(new DateOnly(2026, 6, 1))));

        var result = await CreateHandler().HandleAsync(
            new ReassignBatchSupplierCommand(owner.Id, shop.Id, batch.Id, realSupplier.Id, Session: null),
            CancellationToken.None);

        Assert.Equal(Errors.PostingPeriod.ClosedCode, result.FirstError.Code);
        Assert.Equal(systemSupplier.Id, goods.SupplierId);
        Assert.Equal(systemSupplier.Id, correction.SupplierId);
        Assert.Equal(systemSupplier.Id, batch.SupplierId);
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
