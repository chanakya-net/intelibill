using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Shops.TallySettings;

namespace Intelibill.Application.Unit.Tests.Features.Shops.TallySettings;

public sealed class UpdateShopTallySettingsCommandValidatorTests
{
    private static UpdateShopTallySettingsCommandValidator CreateSut() => new();

    private static UpdateShopTallySettingsCommand CreateCommand(string? companyName, int expectedVersion = 0) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), companyName, expectedVersion);

    [Fact]
    public void Validate_ValidCommand_Succeeds()
    {
        var sut = CreateSut();

        var result = sut.Validate(CreateCommand("Green Mart Retail", 1));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_NegativeExpectedVersion_Fails()
    {
        var sut = CreateSut();

        var result = sut.Validate(CreateCommand("Green Mart Retail", -1));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_CompanyNameTooLong_UsesCatalogueCode()
    {
        var sut = CreateSut();

        var result = sut.Validate(CreateCommand(new string('A', 101)));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorCode == Errors.TallySettings.CompanyNameTooLong.Code);
    }

    [Fact]
    public void Validate_CompanyNameWithControlCharacter_UsesCatalogueCode()
    {
        var sut = CreateSut();

        var result = sut.Validate(CreateCommand("Green\nMart"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorCode == Errors.TallySettings.CompanyNameInvalid.Code);
    }
}
