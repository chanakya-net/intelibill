using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Suppliers.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Suppliers.Commands.AddSupplier;

public sealed class AddSupplierCommandHandler(
    IUserRepository userRepository,
    ISupplierRepository supplierRepository,
    DefinitionCreationTransaction transaction,
    IUnitOfWork unitOfWork)
{
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<SupplierDto>> HandleAsync(AddSupplierCommand command, CancellationToken cancellationToken)
    {
        var actor = await userRepository.GetByIdWithDetailsAsync(command.ActorUserId, cancellationToken);
        if (actor is null)
            return Errors.Auth.UserNotFound;

        var actorMembership = actor.ShopMemberships.FirstOrDefault(sm => sm.ShopId == command.ActiveShopId);
        if (actorMembership is null)
            return Errors.Shop.MembershipNotFound;

        if (actorMembership.Role != ShopRole.Owner)
            return Errors.Supplier.UserIsNotOwner;

        try
        {
            return await transaction.RunAsync<SupplierDto>(command.Session,
                (lease, ct) => CreateAsync(command, lease, ct), cancellationToken);
        }
        catch (Exception ex) when (unitOfWork.IsUniqueViolation(ex, Intelibill.Domain.Common.SupplierConstraints.GstinUnique))
        {
            return Errors.Supplier.GstinAlreadyUsed;
        }
    }

    private async Task<ErrorOr<SupplierDto>> CreateAsync(AddSupplierCommand command, ShopLicenceLease lease, CancellationToken ct)
    {
        if (lease.Decision.EnforcedDenial() is { } denial)
            return denial;

        var profile = SupplierGstProfile.Create(
            command.RegistrationType, command.Gstin, command.StateCode, command.Pan, command.LegalName);
        if (profile.IsError)
            return profile.Errors;
        if (profile.Value.Gstin is { } gstin
            && await supplierRepository.FindByGstinAsync(command.ActiveShopId, gstin, null, ct) is not null)
            return Errors.Supplier.GstinAlreadyUsed;

        var supplier = Supplier.Create(
            command.ActiveShopId,
            command.Name,
            command.ContactPersonName,
            command.ContactPersonPhone,
            new(command.Address, command.City, command.Pin),
            profile.Value,
            command.IsActive,
            command.IsPreferred);

        await supplierRepository.AddAsync(supplier, ct);

        return SupplierReadMapping.ToDto(supplier);
    }
}
