using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class Supplier : BaseEntity
{
    public Guid ShopId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? ContactPersonName { get; private set; }
    public string? ContactPersonPhone { get; private set; }
    public string? Address { get; private set; }
    public string? City { get; private set; }
    public SupplierRegistrationType RegistrationType { get; private set; }
    public string? Gstin { get; private set; }
    public string? StateCode { get; private set; }
    public string? Pan { get; private set; }
    public string? LegalName { get; private set; }
    public string? Pin { get; private set; }
    public bool IsSystem { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsPreferred { get; private set; }

    private Supplier() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on address and gstProfile and name would change exception behavior.
    public static Supplier Create(
        Guid shopId,
        string name,
        string? contactPersonName,
        string? contactPersonPhone,
        SupplierAddress address,
        SupplierGstProfile gstProfile,
        bool isActive,
        bool isPreferred)
    {
        var supplier = new Supplier
        {
            ShopId = shopId,
            Name = name.Trim(),
            ContactPersonName = NormalizeOptional(contactPersonName),
            ContactPersonPhone = NormalizeOptional(contactPersonPhone),
            Address = NormalizeOptional(address.Address),
            City = NormalizeOptional(address.City),
            Pin = NormalizeOptional(address.Pin),
            IsActive = isActive,
            IsPreferred = isPreferred,
        };
        supplier.SetGstProfile(gstProfile);
        return supplier;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

    public static Supplier CreateUnknownSystemSupplier(Guid shopId)
    {
        var supplier = Create(
            shopId,
            "Unknown Supplier",
            null,
            null,
            new(null, null, null),
            SupplierGstProfile.SystemSupplier,
            isActive: true,
            isPreferred: false);
        supplier.IsSystem = true;
        return supplier;
    }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on address and gstProfile and name would change exception behavior.
    public void Update(
        string name,
        string? contactPersonName,
        string? contactPersonPhone,
        SupplierAddress address,
        SupplierGstProfile gstProfile,
        bool isActive,
        bool isPreferred)
    {
        Name = name.Trim();
        ContactPersonName = NormalizeOptional(contactPersonName);
        ContactPersonPhone = NormalizeOptional(contactPersonPhone);
        Address = NormalizeOptional(address.Address);
        City = NormalizeOptional(address.City);
        SetGstProfile(gstProfile);
        Pin = NormalizeOptional(address.Pin);
        IsActive = isActive;
        IsPreferred = isPreferred;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

    private void SetGstProfile(SupplierGstProfile profile)
    {
        RegistrationType = profile.RegistrationType;
        Gstin = profile.Gstin;
        StateCode = profile.StateCode;
        Pan = profile.Pan;
        LegalName = profile.LegalName;
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
