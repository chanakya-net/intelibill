using FluentValidation.TestHelper;
using Intelibill.Application.Features.Items.Commands.UpdateItem;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Unit.Tests.Features.Items.Commands.UpdateItem;

public class UpdateItemCommandValidatorTests
{
    private readonly UpdateItemCommandValidator _validator = new();

    [Fact]
    public void Validate_WhenNameIsEmpty_ReturnsError()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "",
            Barcode: "123",
            Description: null,
            Uom: "kg",
            HsnCode: null,
            DefaultTaxRatePercent: 0m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Name);
    }

    [Fact]
    public void Validate_WhenBarcodeIsEmpty_ReturnsError()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Rice",
            Barcode: "",
            Description: null,
            Uom: "kg",
            HsnCode: null,
            DefaultTaxRatePercent: 0m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Barcode);
    }

    [Fact]
    public void Validate_WhenUomIsEmpty_ReturnsError()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Rice",
            Barcode: "123",
            Description: null,
            Uom: "",
            HsnCode: null,
            DefaultTaxRatePercent: 0m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Uom);
    }

    [Fact]
    public void Validate_WhenNameExceedsMaxLength_ReturnsError()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: new string('a', 181),
            Barcode: "123",
            Description: null,
            Uom: "kg",
            HsnCode: null,
            DefaultTaxRatePercent: 0m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Name);
    }

    [Fact]
    public void Validate_WhenBarcodeExceedsMaxLength_ReturnsError()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Rice",
            Barcode: new string('a', 129),
            Description: null,
            Uom: "kg",
            HsnCode: null,
            DefaultTaxRatePercent: 0m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Barcode);
    }

    [Fact]
    public void Validate_WhenDescriptionExceedsMaxLength_ReturnsError()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Rice",
            Barcode: "123",
            Description: new string('a', 1001),
            Uom: "kg",
            HsnCode: null,
            DefaultTaxRatePercent: 0m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Description);
    }

    [Fact]
    public void Validate_WhenUomExceedsMaxLength_ReturnsError()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Rice",
            Barcode: "123",
            Description: null,
            Uom: new string('a', 33),
            HsnCode: null,
            DefaultTaxRatePercent: 0m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.Uom);
    }

    [Fact]
    public void Validate_WhenValid_NoErrors()
    {
        var command = new UpdateItemCommand(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Rice",
            Barcode: "123",
            Description: "Premium quality rice",
            Uom: "kg",
            HsnCode: "10063090",
            DefaultTaxRatePercent: 5m,
            Session: null);

        var result = _validator.TestValidate(command);

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("ABC123")]
    [InlineData("123456789")]
    public void Validate_WhenHsnCodeInvalid_ReturnsError(string hsnCode)
    {
        var command = CreateValidCommand() with { HsnCode = hsnCode };

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.HsnCode)
            .WithErrorCode("Item.HsnCodeInvalid");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Validate_WhenDefaultTaxRatePercentOutOfRange_ReturnsError(decimal taxRate)
    {
        var command = CreateValidCommand() with { DefaultTaxRatePercent = taxRate };

        var result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(x => x.DefaultTaxRatePercent);
    }

    [Fact]
    public void Validate_WhenScaleOutOfRange_ReturnsQuantityScaleInvalid()
    {
        var result = _validator.TestValidate(CreateValidCommand() with { Uom = "Bundle", QuantityScale = 4 });

        Assert.Contains(result.Errors, e => e.ErrorCode == "Item.QuantityScaleInvalid");
    }

    [Fact]
    public void Validate_WhenScaleContradictsCatalogUnit_ReturnsQuantityScaleMismatch()
    {
        var result = _validator.TestValidate(CreateValidCommand() with { Uom = "kg", QuantityScale = 0 });

        Assert.Contains(result.Errors, e => e.ErrorCode == "Item.QuantityScaleMismatch");
    }

    [Fact]
    public void Validate_WhenSupplyClassInvalid_ReturnsSupplyClassInvalid()
    {
        var result = _validator.TestValidate(CreateValidCommand() with { SupplyClass = (GstSupplyClass)0 });

        result.ShouldHaveValidationErrorFor(x => x.SupplyClass)
            .WithErrorCode("Item.SupplyClassInvalid");
    }

    [Fact]
    public void Validate_WhenCatalogUnitScaleMatches_IsValid()
    {
        var result = _validator.TestValidate(CreateValidCommand() with { Uom = "kg", QuantityScale = 3 });

        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_WhenCustomUnitHasScale_IsValid()
    {
        var result = _validator.TestValidate(CreateValidCommand() with { Uom = "Bundle", QuantityScale = 2 });

        result.ShouldNotHaveAnyValidationErrors();
    }

    private static UpdateItemCommand CreateValidCommand() =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            Name: "Rice",
            Barcode: "123",
            Description: "Premium quality rice",
            Uom: "kg",
            HsnCode: "10063090",
            DefaultTaxRatePercent: 5m,
            Session: null);
}
