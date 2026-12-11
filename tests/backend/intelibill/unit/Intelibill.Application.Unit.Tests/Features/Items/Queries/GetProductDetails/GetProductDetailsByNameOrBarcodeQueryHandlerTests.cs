using Intelibill.Tests.Fixtures;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Items.Queries.GetProductDetails;
using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Items.Queries.GetProductDetails;

public class GetProductDetailsByNameOrBarcodeQueryHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IItemRepository _itemRepository = Substitute.For<IItemRepository>();
    private readonly IInventoryBatchRepository _inventoryBatchRepository = Substitute.For<IInventoryBatchRepository>();
    private readonly ISupplierRepository _supplierRepository = Substitute.For<ISupplierRepository>();
    private readonly IExternalProductLookupService _externalProductLookupService = Substitute.For<IExternalProductLookupService>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();

    [Fact]
    public async Task HandleAsync_WhenUserMissing_ReturnsUserNotFound()
    {
        var query = CreateQuery(Guid.NewGuid(), Guid.NewGuid(), productName: "Rice", barcode: null, authorizationHeader: null);
        _userRepository.GetByIdWithDetailsAsync(query.UserId, Arg.Any<CancellationToken>()).Returns((User?)null);

        var sut = CreateSut();
        var result = await sut.HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Auth.UserNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenMembershipMissing_ReturnsMembershipNotFound()
    {
        var user = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var query = CreateQuery(user.Id, Guid.NewGuid(), productName: "Rice", barcode: null, authorizationHeader: null);
        _userRepository.GetByIdWithDetailsAsync(query.UserId, Arg.Any<CancellationToken>()).Returns(user);

        var sut = CreateSut();
        var result = await sut.HandleAsync(query, CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Shop.MembershipNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenBatchHasActiveSupplier_ReturnsSupplierDetails()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var item = Item.Create(shop.Id, "Rice", "Premium Rice", "kg", "111", true, owner.Id);
        item.UpdateTaxDefaults("1001", 18m, false);
        var supplier = Supplier.Create(
            owner.Id,
            "Acme Foods",
            null,
            null,
            new("Street", "City", "560001"),
            TestSupplierProfiles.Karnataka,
            true,
            false);
        var batch = CreateBatch(
            shop.Id,
            item.Id,
            owner.Id,
            supplier.Id,
            costPrice: 80m,
            mrp: 120m,
            salesPrice: 100m,
            taxRatePercent: 5m,
            taxIncluded: true);

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _itemRepository.GetByNameAsync(shop.Id, "Rice", Arg.Any<CancellationToken>()).Returns(item);
        _inventoryBatchRepository.GetByItemAsync(shop.Id, item.Id, Arg.Any<CancellationToken>()).Returns([batch]);
        _supplierRepository.GetByIdAsync(supplier.Id, Arg.Any<CancellationToken>()).Returns(supplier);

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            CreateQuery(owner.Id, shop.Id, productName: "Rice", barcode: null, authorizationHeader: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("Rice", result.Value.Name);
        Assert.Equal("Premium Rice", result.Value.Description);
        Assert.Equal("kg", result.Value.Uom);
        Assert.Equal(80m, result.Value.CostPrice);
        Assert.Equal(120m, result.Value.Mrp);
        Assert.Equal(100m, result.Value.SalesPrice);
        Assert.Equal(supplier.Id, result.Value.SupplierId);
        Assert.Equal("Acme Foods", result.Value.SupplierName);
        Assert.True(result.Value.TaxIncluded);
        Assert.Equal(5m, result.Value.TaxRatePercent);
        Assert.Equal("1001", result.Value.HsnCode);

        await _itemRepository.DidNotReceive().AddAsync(Arg.Any<Item>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAndCommitAsync(Arg.Any<CancellationToken>());
        await _externalProductLookupService.DidNotReceive().LookupByBarcodeAsync(
            Arg.Any<string>(),
            Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenBatchHasInactiveSupplier_FallsBackToProductTaxDefaults()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var barcode = CreateQrLikeBarcode();
        var item = Item.Create(shop.Id, "Tea", null, "box", barcode, true, owner.Id);
        item.UpdateTaxDefaults("0902", 18m, true);
        var inactiveSupplier = Supplier.Create(
            owner.Id,
            "Old Supplier",
            null,
            null,
            new("Street", "City", "560001"),
            TestSupplierProfiles.Karnataka,
            false,
            false);
        var batch = CreateBatch(
            shop.Id,
            item.Id,
            owner.Id,
            inactiveSupplier.Id,
            costPrice: 20m,
            mrp: 30m,
            salesPrice: 25m,
            taxRatePercent: 12m,
            taxIncluded: true);

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _itemRepository.GetByBarcodeAsync(shop.Id, barcode, Arg.Any<CancellationToken>()).Returns(item);
        _inventoryBatchRepository.GetByItemAsync(shop.Id, item.Id, Arg.Any<CancellationToken>()).Returns([batch]);
        _supplierRepository.GetByIdAsync(inactiveSupplier.Id, Arg.Any<CancellationToken>()).Returns(inactiveSupplier);

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            CreateQuery(owner.Id, shop.Id, productName: null, barcode: barcode, authorizationHeader: null),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("Tea", result.Value.Name);
        Assert.Null(result.Value.SupplierId);
        Assert.Null(result.Value.SupplierName);
        Assert.True(result.Value.TaxIncluded);
        Assert.Equal(18m, result.Value.TaxRatePercent);
        Assert.Equal("0902", result.Value.HsnCode);
    }

    [Fact]
    public async Task HandleAsync_WhenBarcodeMissingInDb_UsesExternalLookup_PersistsItemAndReturnsDefaults()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var barcode = CreateQrLikeBarcode();
        const string authHeader = "Bearer token-123";

        Item? persistedItem = null;

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _itemRepository.GetByBarcodeAsync(shop.Id, barcode, Arg.Any<CancellationToken>()).Returns((Item?)null);
        _externalProductLookupService.LookupByBarcodeAsync(barcode, authHeader, Arg.Any<CancellationToken>())
            .Returns(new ExternalProductLookupResult("Lookup Rice", "From external API", null));
        _itemRepository.AddAsync(Arg.Do<Item>(item => persistedItem = item), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _inventoryBatchRepository.GetByItemAsync(shop.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns([]);

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            CreateQuery(owner.Id, shop.Id, productName: null, barcode: barcode, authorizationHeader: authHeader),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(persistedItem);
        Assert.Equal("Lookup Rice", persistedItem.Name);
        Assert.Equal(barcode, persistedItem.Barcode);

        Assert.Equal("Lookup Rice", result.Value.Name);
        Assert.Equal("From external API", result.Value.Description);
        Assert.Equal("Unit", result.Value.Uom);
        Assert.Equal(0m, result.Value.CostPrice);
        Assert.Equal(0m, result.Value.Mrp);
        Assert.Equal(0m, result.Value.SalesPrice);
        Assert.Null(result.Value.SupplierId);
        Assert.Null(result.Value.SupplierName);
        Assert.False(result.Value.TaxIncluded);
        Assert.Equal(0m, result.Value.TaxRatePercent);
        Assert.Null(result.Value.HsnCode);

        await _externalProductLookupService.Received(1).LookupByBarcodeAsync(barcode, authHeader, Arg.Any<CancellationToken>());
        await _itemRepository.Received(1).AddAsync(Arg.Any<Item>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAndCommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenBarcodeMissingInDb_AndExternalLookupFails_ReturnsNotFound()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var barcode = CreateQrLikeBarcode();
        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _itemRepository.GetByBarcodeAsync(shop.Id, barcode, Arg.Any<CancellationToken>()).Returns((Item?)null);
        _externalProductLookupService.LookupByBarcodeAsync(barcode, "Bearer token-404", Arg.Any<CancellationToken>())
            .Returns((ExternalProductLookupResult?)null);

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            CreateQuery(owner.Id, shop.Id, productName: null, barcode: barcode, authorizationHeader: "Bearer token-404"),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("product.not_found", result.FirstError.Code);

        await _itemRepository.DidNotReceive().AddAsync(Arg.Any<Item>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAndCommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenExternalLookupReturnsError_PropagatesError()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var barcode = CreateQrLikeBarcode();
        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _itemRepository.GetByBarcodeAsync(shop.Id, barcode, Arg.Any<CancellationToken>()).Returns((Item?)null);
        _externalProductLookupService.LookupByBarcodeAsync(barcode, "Bearer token-500", Arg.Any<CancellationToken>())
            .Returns(Error.Failure("product.lookup.failed", "External lookup failed."));

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            CreateQuery(owner.Id, shop.Id, productName: null, barcode: barcode, authorizationHeader: "Bearer token-500"),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("product.lookup.failed", result.FirstError.Code);
        await _itemRepository.DidNotReceive().AddAsync(Arg.Any<Item>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAndCommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenExistingItemHasNoBatches_ReturnsProductDefaultsWithZeroPricing()
    {
        var owner = User.CreateWithEmail("owner@test.com", "hash", "Owner", "One");
        var shop = Shop.Create("Main", "Address", "City", "State", "560001", null, null, null);
        owner.AddShopMembership(ShopMembership.Create(shop.Id, owner.Id, ShopRole.Owner, true));

        var barcode = CreateQrLikeBarcode();
        var item = Item.Create(shop.Id, "Known", null, "kg", barcode, true, owner.Id);
        item.UpdateTaxDefaults("HSN-123", 12m, true);

        _userRepository.GetByIdWithDetailsAsync(owner.Id, Arg.Any<CancellationToken>()).Returns(owner);
        _itemRepository.GetByBarcodeAsync(shop.Id, barcode, Arg.Any<CancellationToken>()).Returns(item);
        _inventoryBatchRepository.GetByItemAsync(shop.Id, item.Id, Arg.Any<CancellationToken>()).Returns([]);

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            CreateQuery(owner.Id, shop.Id, productName: null, barcode: barcode, authorizationHeader: "Bearer token"),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("Known", result.Value.Name);
        Assert.Equal("kg", result.Value.Uom);
        Assert.Equal(0m, result.Value.CostPrice);
        Assert.Equal(0m, result.Value.Mrp);
        Assert.Equal(0m, result.Value.SalesPrice);
        Assert.Null(result.Value.SupplierId);
        Assert.Null(result.Value.SupplierName);
        Assert.True(result.Value.TaxIncluded);
        Assert.Equal(12m, result.Value.TaxRatePercent);
        Assert.Equal("HSN-123", result.Value.HsnCode);
        await _externalProductLookupService.DidNotReceive().LookupByBarcodeAsync(
            Arg.Any<string>(),
            Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    private static string CreateQrLikeBarcode() =>
        $"QR|01|{Guid.NewGuid():N}|TRACE|{Guid.NewGuid():N}|PAYLOAD|{new string('A', 24)}";

    private DefinitionCreationTransaction CreateTransaction()
    {
        var authority = Substitute.For<ILiveSessionAuthority>();
        authority.IsValidAsync(Arg.Any<SessionClaims>(), Arg.Any<CancellationToken>()).Returns(true);
        return new(_unitOfWork, authority, Substitute.For<IShopLicenceFence>());
    }

    private GetProductDetailsByNameOrBarcodeQueryHandler CreateSut() =>
        new(
            _userRepository,
            _itemRepository,
            _inventoryBatchRepository,
            _supplierRepository,
            _externalProductLookupService,
            CreateTransaction(),
            Substitute.For<ISuspensionAccessReader>(),
            _unitOfWork);

    private static GetProductDetailsByNameOrBarcodeQuery CreateQuery(
        Guid userId,
        Guid shopId,
        string? productName,
        string? barcode,
        string? authorizationHeader) =>
        new(new(userId, Guid.NewGuid(), 0, 0, shopId, "Owner"), productName, barcode, authorizationHeader);

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static InventoryBatch CreateBatch(
        Guid shopId,
        Guid itemId,
        Guid actorId,
        Guid? supplierId,
        decimal costPrice,
        decimal mrp,
        decimal salesPrice,
        decimal taxRatePercent,
        bool taxIncluded)
#pragma warning restore IB1004
    {
        var batchResult = InventoryBatch.Create(
            shopId,
            itemId,
            batchNumber: "B-001",
            quantity: 10m,
            costPrice: costPrice,
            mrp: mrp,
            salesPrice: salesPrice,
            taxRatePercent: taxRatePercent,
            taxIncluded: taxIncluded,
            expiryDate: null,
            manufacturingDate: null,
            supplierId: supplierId,
            createdBy: actorId);

        return batchResult.Value;
    }
}
