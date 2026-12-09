using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Parties;
using Intelibill.Application.Features.Suppliers.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Suppliers.Commands.AddSupplier;

public sealed class AddSupplierCommandHandler(
    IUserRepository userRepository,
    ISupplierRepository supplierRepository,
    PartyCreation creation,
    PartyCounterpartCreation counterpart)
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

        return await creation.RunAsync<SupplierDto>(command.Session, command.GstLookupId,
            (lease, ct) => CreateAsync(command, lease, ct), cancellationToken);
    }

    private async Task<ErrorOr<SupplierDto>> CreateAsync(AddSupplierCommand command, ShopLicenceLease lease, CancellationToken ct)
    {
        if (lease.Decision.EnforcedDenial() is { } denial)
            return denial;

        var profile = SupplierGstProfile.Create(
            command.RegistrationType, command.Gstin, command.StateCode, command.Pan, command.LegalName);
        if (profile.IsError)
            return profile.Errors;
        if (await counterpart.SupplierGstinExistsAsync(command.ActiveShopId, profile.Value.Gstin, ct))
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

        var lookup = creation.StageLookup(supplier, command.Session, command.GstLookupId);
        if (lookup.IsError)
            return lookup.Errors;

        if (command.AlsoAddAsCustomer)
        {
            var added = await counterpart.StageCustomerAsync(supplier, ct);
            if (added.IsError)
                return added.Errors;
        }

        await supplierRepository.AddAsync(supplier, ct);

        return SupplierReadMapping.ToDto(supplier);
    }
}
