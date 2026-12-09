using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Customers.DTOs;
using Intelibill.Application.Features.Customers.Services;
using Intelibill.Application.Features.Parties;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Customers.Commands.AddCustomer;

public sealed class AddCustomerCommandHandler(
    ICustomerRepository customerRepository,
    PartyCreation creation,
    IUserRepository userRepository,
    PartyCounterpartCreation counterpart)
{
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<CustomerDto>> HandleAsync(AddCustomerCommand command, CancellationToken cancellationToken)
    {
        var mayChangeCredit = await CustomerCreditSettingsAuthorization.CanChangeAsync(
            userRepository, command.ActorUserId, command.ShopId, cancellationToken);
        if (mayChangeCredit.IsError)
            return mayChangeCredit.Errors;

        // Staff cannot grant credit: their customers start with none until an owner or manager decides.
        var grantsCredit = command.CreditLimit > 0m
            || command.CreditTermsDays is not null
            || command.CreditPolicyMode != CreditPolicyMode.NoCredit;
        if (!mayChangeCredit.Value && grantsCredit)
            return Errors.CustomerCredit.SettingsChangeNotPermitted;

        return await creation.RunAsync<CustomerDto>(command.Session, command.GstLookupId,
            (lease, ct) => CreateAsync(command, lease, ct), cancellationToken);
    }

    private async Task<ErrorOr<CustomerDto>> CreateAsync(
        AddCustomerCommand command, ShopLicenceLease lease, CancellationToken cancellationToken)
    {
        if (lease.Decision.EnforcedDenial() is { } denial)
            return denial;
        if (command.AlsoAddAsSupplier && command.Session.ActiveShopRole != nameof(ShopRole.Owner))
            return Errors.Supplier.UserIsNotOwner;

        var customer = Customer.Create(
            command.ShopId,
            command.Name,
            command.PhoneNumber,
            command.Address,
            command.IsActive,
            command.CreditLimit);

        var registration = customer.SetGstRegistration(command.RegistrationType, command.Gstin, command.StateCode, command.Uin);
        if (registration.IsError)
            return registration.Errors;

        var policy = customer.SetCreditPolicy(command.CreditPolicyMode, command.CreditTermsDays);
        if (policy.IsError)
            return policy.Errors;

        var lookup = creation.StageLookup(customer, command.Session, command.GstLookupId);
        if (lookup.IsError)
            return lookup.Errors;

        if (command.AlsoAddAsSupplier)
        {
            var added = await counterpart.StageSupplierAsync(customer, command.SupplierCity, command.SupplierPin, cancellationToken);
            if (added.IsError)
                return added.Errors;
        }

        await customerRepository.AddAsync(customer, cancellationToken);

        return CustomerDto.Saved(customer);
    }
}
