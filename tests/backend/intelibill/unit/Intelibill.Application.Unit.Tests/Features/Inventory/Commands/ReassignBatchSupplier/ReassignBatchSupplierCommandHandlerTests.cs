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

public partial class ReassignBatchSupplierCommandHandlerTests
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

    private (
        User Owner,
        Shop Shop,
        Supplier Placeholder,
        Supplier Target,
        InventoryBatch Batch,
        PurchaseReceiptValue Receipt) ArrangeReceiptUnderPlaceholder()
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
}
