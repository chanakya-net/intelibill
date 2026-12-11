using Intelibill.Application.Common.Licensing;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Customers.DTOs;
using Intelibill.Application.Features.Customers.Services;
using Intelibill.Application.Features.Parties;
using PartyGstLookupConstraints = Intelibill.Domain.Common.PartyGstLookupConstraints;
using SupplierConstraints = Intelibill.Domain.Common.SupplierConstraints;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Customers.Commands.AddCustomer;

public sealed class AddCustomerCommandHandler(
    ICustomerRepository customerRepository,
    DefinitionCreationTransaction transaction,
    IUnitOfWork unitOfWork,
    PartyCreation creation,
    IUserRepository userRepository,
    PartyCounterpartCreation counterpart)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.OperationalCapacity)]
    public async Task<ErrorOr<CustomerDto>> HandleAsync(AddCustomerCommand command, CancellationToken cancellationToken)
    {
        var mayChangeCredit = await CustomerCreditSettingsAuthorization.CanChangeAsync(
            userRepository, command.ActorUserId, command.ShopId, cancellationToken);
        if (mayChangeCredit.IsError)
        {
            return mayChangeCredit.Errors;
        }

        // Staff cannot grant credit: their customers start with none until an owner or manager decides.
        var grantsCredit = command.CreditLimit > 0m
            || command.CreditTermsDays is not null
            || command.CreditPolicyMode != CreditPolicyMode.NoCredit;
        if (!mayChangeCredit.Value && grantsCredit)
        {
            return Errors.CustomerCredit.SettingsChangeNotPermitted;
        }

        if (command.AlsoAddAsSupplier && command.Session.ActiveShopRole != nameof(ShopRole.Owner))
        {
            return Errors.Supplier.UserIsNotOwner;
        }

        try
        {
            var result = await transaction.RunAsync<CustomerDto>(command.Session,
                (lease, ct) => CreateAsync(command, lease, ct), cancellationToken);
            if (!result.IsError)
            {
                creation.ClearDraft(command.GstLookupId);
            }

            return result;
        }
        catch (Exception ex) when (unitOfWork.IsUniqueViolation(ex, SupplierConstraints.GstinUnique))
        {
            return Errors.Supplier.GstinAlreadyUsed;
        }
        catch (Exception ex) when (unitOfWork.IsUniqueViolation(ex, PartyGstLookupConstraints.PrimaryKey))
        {
            return Errors.Shop.GstLookupExpired;
        }
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<CustomerDto>> CreateAsync(
        AddCustomerCommand command, ShopLicenceLease lease, CancellationToken cancellationToken)
    {
        if (lease.Decision.EnforcedDenial() is { } denial)
        {
            return denial;
        }

        var customer = Customer.Create(
            command.ShopId,
            command.Name,
            command.PhoneNumber,
            command.Address,
            command.IsActive,
            command.CreditLimit);

        var registration = customer.SetGstRegistration(command.RegistrationType, command.Gstin, command.StateCode, command.Uin);
        if (registration.IsError)
        {
            return registration.Errors;
        }

        var policy = customer.SetCreditPolicy(command.CreditPolicyMode, command.CreditTermsDays);
        if (policy.IsError)
        {
            return policy.Errors;
        }

        var lookup = creation.StageLookup(customer, command.Session, command.GstLookupId);
        if (lookup.IsError)
        {
            return lookup.Errors;
        }

        if (command.AlsoAddAsSupplier)
        {
            var added = await counterpart.StageSupplierAsync(
                customer, command.SupplierCity, command.SupplierPin, cancellationToken, lookup.Value?.LegalName);
            if (added.IsError)
            {
                return added.Errors;
            }
        }

        await customerRepository.AddAsync(customer, cancellationToken);

        return CustomerDto.Saved(customer);
    }
}
