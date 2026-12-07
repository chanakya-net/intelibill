using FluentValidation.TestHelper;
using Intelibill.Application.Features.Services.Commands.UpdateService;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Unit.Tests.Features.Services.Commands.UpdateService;

public class UpdateServiceCommandValidatorTests
{
    private readonly UpdateServiceCommandValidator _validator = new();

    [Fact]
    public void Validate_WhenNameIsEmpty_ReturnsError()
    {
        var command = new UpdateServiceCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: string.Empty,
            Description: null,
            Price: 120m,
            HsnCode: null,
            TaxRatePercent: 18m,
            TaxIncluded: false,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Name);
    }

    [Fact]
    public void Validate_WhenPriceIsZero_ReturnsError()
    {
        var command = new UpdateServiceCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Consulting",
            Description: null,
            Price: 0m,
            HsnCode: null,
            TaxRatePercent: 18m,
            TaxIncluded: false,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Price);
    }

    [Theory]
    [InlineData("ABC")]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("1234567")]
    public void Validate_WhenHsnCodeInvalid_ReturnsError(string hsnCode)
    {
        var command = CreateValidCommand() with { HsnCode = hsnCode };

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.HsnCode)
            .WithErrorCode("Service.HsnCodeInvalid");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validate_WhenTaxRateInvalid_ReturnsError(decimal taxRate)
    {
        var command = CreateValidCommand() with { TaxRatePercent = taxRate };

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.TaxRatePercent);
    }

    [Fact]
    public void Validate_WhenSupplyClassInvalid_ReturnsSupplyClassInvalid()
    {
        var result = _validator.TestValidate(CreateValidCommand() with { SupplyClass = (GstSupplyClass)0 });

        result.ShouldHaveValidationErrorFor(x => x.SupplyClass)
            .WithErrorCode("Service.SupplyClassInvalid");
    }

    private static UpdateServiceCommand CreateValidCommand() =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Consulting",
            Description: "Professional support",
            Price: 120m,
            HsnCode: "1001",
            TaxRatePercent: 18m,
            TaxIncluded: false,
            Session: null);
}
