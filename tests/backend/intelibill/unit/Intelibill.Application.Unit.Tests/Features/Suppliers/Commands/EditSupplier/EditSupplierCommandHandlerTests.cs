using Intelibill.Tests.Fixtures;
using Intelibill.Application.Features.SupplierReturns.Services;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Suppliers.Commands.EditSupplier;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Suppliers.Commands.EditSupplier;

public class EditSupplierCommandHandlerTests
{
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly ISupplierRepository _supplierRepository = Substitute.For<ISupplierRepository>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();

    private readonly ILiveSessionAuthority _authority = Substitute.For<ILiveSessionAuthority>();
    private readonly IShopLicenceFence _fence = Substitute.For<IShopLicenceFence>();

    public EditSupplierCommandHandlerTests()
    {
        _authority.IsValidAsync(Arg.Any<SessionClaims>(), Arg.Any<CancellationToken>()).Returns(true);
        _fence.EnterAsync(Arg.Any<Guid>(), LicenceAction.OperationalCapacity, Arg.Any<CancellationToken>())
            .Returns(call => new ShopLicenceLease(call.Arg<Guid>(), null, null, null, new(LicenceOutcome.Allowed, true)));
    }

    [Fact]
    public async Task HandleAsync_WhenSupplierNotFound_ReturnsNotFound()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "29", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _supplierRepository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((Supplier?)null);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(new EditSupplierCommand(
            new SessionClaims(actor.Id, Guid.NewGuid(), 0, 0, shop.Id, null), Guid.NewGuid(),
            "Updated", null, null, "Address", "City", "29", "560001", true, false), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Supplier.SupplierNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenSupplierBelongsToDifferentShop_ReturnsNotFound()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "29", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var otherShopId = Guid.NewGuid();
        var supplier = Supplier.Create(
            otherShopId,
            "Other",
            null,
            null,
            new("Addr", "City", "560001"),
            TestSupplierProfiles.Karnataka,
            true,
            false);

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _supplierRepository.GetByIdAsync(supplier.Id, Arg.Any<CancellationToken>()).Returns(supplier);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(new EditSupplierCommand(
            new SessionClaims(actor.Id, Guid.NewGuid(), 0, 0, shop.Id, null), supplier.Id,
            "Updated", null, null, "Address", "City", "29", "560001", true, false), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Supplier.SupplierNotFound.Code, result.FirstError.Code);
    }

    [Fact]
    public async Task HandleAsync_WhenValid_UpdatesSupplier()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "29", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var supplier = Supplier.Create(
            shop.Id, "Old", "Person", "+919999999999", new("Old Address", "City", "560001"), TestSupplierProfiles.Karnataka, true, false);

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _supplierRepository.GetByIdAsync(supplier.Id, Arg.Any<CancellationToken>()).Returns(supplier);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(new EditSupplierCommand(
            new SessionClaims(actor.Id, Guid.NewGuid(), 0, 0, shop.Id, null), supplier.Id,
            "Updated", "New Person", "+918888888888", "42 MG Road", "Bengaluru", "29", "560002", false, true),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal("Updated", result.Value.Name);
        Assert.True(result.Value.IsPreferred);
        Assert.False(result.Value.IsActive);
        _supplierRepository.Received(1).Update(Arg.Is<Supplier>(s => s.Name == "Updated" && s.Pin == "560002"));
        await _unitOfWork.Received(1).SaveChangesAndCommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenSystemSupplier_ReturnsCannotModifySystemSupplier()
    {
        var actor = User.CreateWithEmail("owner@test.com", "hash", "Owner", "User");
        var shop = Shop.Create("Main", "Address", "City", "29", "560001", null, null, null);
        actor.AddShopMembership(ShopMembership.Create(shop.Id, actor.Id, ShopRole.Owner, true));

        var systemSupplier = Supplier.CreateUnknownSystemSupplier(shop.Id);

        _userRepository.GetByIdWithDetailsAsync(actor.Id, Arg.Any<CancellationToken>()).Returns(actor);
        _supplierRepository.GetByIdAsync(systemSupplier.Id, Arg.Any<CancellationToken>()).Returns(systemSupplier);

        var handler = CreateHandler();
        var result = await handler.HandleAsync(new EditSupplierCommand(
            new SessionClaims(actor.Id, Guid.NewGuid(), 0, 0, shop.Id, null), systemSupplier.Id,
            "Updated", null, null, string.Empty, string.Empty, string.Empty, string.Empty, true, false),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Supplier.CannotModifySystemSupplier.Code, result.FirstError.Code);
        await _unitOfWork.DidNotReceive().SaveChangesAndCommitAsync(Arg.Any<CancellationToken>());
    }
    private EditSupplierCommandHandler CreateHandler() =>
        new(
            _userRepository,
            _supplierRepository,
            new DefinitionCreationTransaction(_unitOfWork, _authority, _fence),
            Substitute.For<ISupplierReturnMutationLock>(),
            _authority,
            _unitOfWork);
}
