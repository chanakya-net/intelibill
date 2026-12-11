using ErrorOr;
using Intelibill.Application.Common.Errors;
using Gstin = Intelibill.Domain.Common.Gstin;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Parties;

public sealed class PartyCounterpartCreation(ICustomerRepository customers, ISupplierRepository suppliers)
{
#pragma warning disable CA1062 // An explicit null guard on customer would change exception behavior.
    public async Task<ErrorOr<Success>> StageSupplierAsync(
        Customer customer,
        string? city,
        string? pin,
        CancellationToken ct,
        string? legalName = null)
    {
        var registrationType = customer.EffectiveRegistrationType switch
        {
            CustomerRegistrationType.Regular => SupplierRegistrationType.Regular,
            CustomerRegistrationType.Composition => SupplierRegistrationType.Composition,
            CustomerRegistrationType.Sez => SupplierRegistrationType.Sez,
            CustomerRegistrationType.Unregistered => SupplierRegistrationType.Unregistered,
            _ => (SupplierRegistrationType?)null,
        };
        if (registrationType is null)
        {
            return Errors.Party.CounterpartRegistrationUnsupported;
        }

        var pan = customer.Gstin is { Length: Gstin.Length } gstin ? gstin[2..12] : null;
        var boundedLegalName = legalName?.Trim() is { Length: > 0 } trimmed
            ? trimmed[..Math.Min(trimmed.Length, SupplierGstProfile.LegalNameMaxLength)]
            : null;
        var profile = SupplierGstProfile.Create(
            registrationType.Value, customer.Gstin, customer.StateCode, pan, boundedLegalName);
        if (profile.IsError)
        {
            return profile.Errors;
        }

        if (await SupplierGstinExistsAsync(customer.ShopId, profile.Value.Gstin, ct))
        {
            return Errors.Supplier.GstinAlreadyUsed;
        }

        var supplier = Supplier.Create(
            customer.ShopId, customer.Name, null, customer.PhoneNumber,
            new(customer.Address, city, pin), profile.Value, customer.IsActive, isPreferred: false);
        await suppliers.AddAsync(supplier, ct);
        return Result.Success;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on supplier would change exception behavior.
    public async Task<ErrorOr<Success>> StageCustomerAsync(Supplier supplier, CancellationToken ct)
    {
        var registrationType = supplier.RegistrationType switch
        {
            SupplierRegistrationType.Regular => CustomerRegistrationType.Regular,
            SupplierRegistrationType.Composition => CustomerRegistrationType.Composition,
            SupplierRegistrationType.Sez => CustomerRegistrationType.Sez,
            SupplierRegistrationType.Unregistered => CustomerRegistrationType.Unregistered,
            _ => (CustomerRegistrationType?)null,
        };
        if (registrationType is null)
        {
            return Errors.Party.CounterpartRegistrationUnsupported;
        }

        if (supplier.ContactPersonPhone is not { } phone)
        {
            return Errors.Customer.PhoneNumberRequired;
        }

        var customer = Customer.Create(supplier.ShopId, supplier.Name, phone, supplier.Address, supplier.IsActive);
        var registration = customer.SetGstRegistration(registrationType, supplier.Gstin, supplier.StateCode);
        if (registration.IsError)
        {
            return registration.Errors;
        }

        await customers.AddAsync(customer, ct);
        return Result.Success;
    }
#pragma warning restore CA1062

    public async Task<bool> SupplierGstinExistsAsync(Guid shopId, string? gstin, CancellationToken ct) =>
        gstin is not null && await suppliers.FindByGstinAsync(shopId, gstin, null, ct) is not null;
}
