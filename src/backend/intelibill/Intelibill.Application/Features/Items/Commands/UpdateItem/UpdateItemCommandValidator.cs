using FluentValidation;
using Intelibill.Domain.Enums;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Items.Commands.UpdateItem;

public sealed class UpdateItemCommandValidator : AbstractValidator<UpdateItemCommand>
{
    public UpdateItemCommandValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithErrorCode(Errors.Item.NameRequired.Code)
            .MaximumLength(180);

        RuleFor(x => x.Barcode)
            .NotEmpty().WithErrorCode(Errors.Item.BarcodeRequired.Code)
            .MaximumLength(128);

        RuleFor(x => x.Uom)
            .NotEmpty().WithErrorCode(Errors.Item.UomRequired.Code)
            .MaximumLength(32);

        RuleFor(x => x.QuantityScale)
            .InclusiveBetween(0, QuantityUnits.MaxScale)
            .WithErrorCode(Errors.Item.QuantityScaleInvalid.Code)
            .When(x => x.QuantityScale.HasValue);

        RuleFor(x => x)
            .Must(x => QuantityUnits.Resolve(x.Uom)!.Scale == x.QuantityScale)
            .OverridePropertyName(nameof(UpdateItemCommand.QuantityScale))
            .WithErrorCode(Errors.Item.QuantityScaleMismatch.Code)
            .WithMessage(Errors.Item.QuantityScaleMismatch.Description)
            .When(x => x.QuantityScale is >= 0 and <= QuantityUnits.MaxScale && QuantityUnits.Resolve(x.Uom) is not null);

        RuleFor(x => x.Description)
            .MaximumLength(1000);

        RuleFor(x => x.HsnCode)
            .MaximumLength(20)
            .Must(value => value is null || HsnCode.IsWellFormed(value))
            .WithErrorCode(Errors.Item.HsnCodeInvalid.Code)
            .WithMessage(Errors.Item.HsnCodeInvalid.Description)
            .When(x => !string.IsNullOrWhiteSpace(x.HsnCode));

        RuleFor(x => x.DefaultTaxRatePercent)
            .InclusiveBetween(0m, 100m);

        RuleFor(x => x.SupplyClass)
            .IsInEnum()
            .WithErrorCode(Errors.Item.SupplyClassInvalid.Code)
            .WithMessage(Errors.Item.SupplyClassInvalid.Description);

        // Checkout refuses tax on a non-taxable line, so refuse the catalogue entry that would cause it.
        RuleFor(x => x.DefaultTaxRatePercent)
            .Equal(0m)
            .WithErrorCode(Errors.Item.SupplyClassRateMismatch.Code)
            .WithMessage(Errors.Item.SupplyClassRateMismatch.Description)
            .When(x => x.DefaultTaxRatePercent.HasValue && x.SupplyClass != GstSupplyClass.Taxable);
    }
}
