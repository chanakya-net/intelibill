using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class PartyGstProfileTests
{
    private const string Gstin = "29ABCDE1234F1ZW";

    [Theory]
    [InlineData(SupplierRegistrationType.Regular)]
    [InlineData(SupplierRegistrationType.Composition)]
    [InlineData(SupplierRegistrationType.Sez)]
    public void RegisteredSupplier_NormalizesIdentityAndDefaultsState(SupplierRegistrationType type)
    {
        var result = SupplierGstProfile.Create(type, $" {Gstin.ToLowerInvariant()} ", null, " abcde1234f ", " Legal name ");

        Assert.False(result.IsError);
        Assert.Equal(type, result.Value.RegistrationType);
        Assert.Equal(Gstin, result.Value.Gstin);
        Assert.Equal("29", result.Value.StateCode);
        Assert.Equal("ABCDE1234F", result.Value.Pan);
        Assert.Equal("Legal name", result.Value.LegalName);
    }

    [Theory]
    [InlineData(SupplierRegistrationType.Regular, null, null, null, "Supplier.GstinRequired")]
    [InlineData(SupplierRegistrationType.Composition, "29ABCDE1234F1Z0", null, null, "Supplier.GstinInvalid")]
    [InlineData(SupplierRegistrationType.Sez, Gstin, "27", null, "Supplier.GstinStateMismatch")]
    [InlineData(SupplierRegistrationType.Regular, Gstin, "96", null, "Supplier.StateCodeInvalid")]
    [InlineData(SupplierRegistrationType.Regular, Gstin, null, "FFFFF4321J", "Supplier.PanGstinMismatch")]
    [InlineData(SupplierRegistrationType.Unregistered, Gstin, "29", null, "Supplier.GstinNotAllowed")]
    [InlineData(SupplierRegistrationType.Unregistered, null, null, null, "Supplier.StateRequired")]
    [InlineData(SupplierRegistrationType.Unregistered, null, "29", "123", "Supplier.PanInvalid")]
    [InlineData(SupplierRegistrationType.Overseas, null, "29", null, "Supplier.OverseasStateInvalid")]
    [InlineData(SupplierRegistrationType.Overseas, null, null, "ABCDE1234F", "Supplier.PanNotAllowed")]
    [InlineData(SupplierRegistrationType.Overseas, Gstin, null, null, "Supplier.GstinNotAllowed")]
    public void SupplierProfile_RejectsInvalidCombination(
        SupplierRegistrationType type, string? gstin, string? state, string? pan, string expected)
    {
        var result = SupplierGstProfile.Create(type, gstin, state, pan, null);

        Assert.True(result.IsError);
        Assert.Equal(expected, result.FirstError.Code);
    }

    [Fact]
    public void OverseasSupplier_DefaultsToForeignCountryCode()
    {
        var result = SupplierGstProfile.Create(SupplierRegistrationType.Overseas, null, null, null, null);

        Assert.False(result.IsError);
        Assert.Equal("96", result.Value.StateCode);
    }

    [Fact]
    public void SystemSupplier_HasNoGstIdentifiers()
    {
        var supplier = Supplier.CreateUnknownSystemSupplier(Guid.NewGuid());

        Assert.True(supplier.IsSystem);
        Assert.Equal(SupplierRegistrationType.Unregistered, supplier.RegistrationType);
        Assert.Null(supplier.Gstin);
        Assert.Null(supplier.StateCode);
    }

    [Fact]
    public void PanValidation_NormalizesAndMatchesTheIdentifier()
    {
        Assert.True(Pan.IsValid(" abcde1234f "));
        Assert.False(Pan.IsValid("abcde1234"));
        Assert.True(Pan.MatchesGstin(" abcde1234f ", Gstin));
        Assert.False(Pan.MatchesGstin("FFFFF4321J", Gstin));
    }

    [Fact]
    public void Customer_DerivesRegistrationTypeAndAcceptsExplicitUin()
    {
        var customer = Customer.Create(Guid.NewGuid(), "Buyer", "9999999999", null);

        Assert.Equal(CustomerRegistrationType.Unregistered, customer.EffectiveRegistrationType);
        Assert.False(customer.SetGstRegistration(null, Gstin, null).IsError);
        Assert.Equal(CustomerRegistrationType.Regular, customer.EffectiveRegistrationType);
        Assert.Null(customer.RegistrationType);
        Assert.False(customer.SetGstRegistration(CustomerRegistrationType.Uin, "07AAA1234567AB1", null).IsError);
        Assert.Equal(CustomerRegistrationType.Uin, customer.EffectiveRegistrationType);
        Assert.Equal("07", customer.StateCode);
        Assert.Equal("07AAA1234567AB1", customer.Uin);
        Assert.Null(customer.Gstin);
    }
}
