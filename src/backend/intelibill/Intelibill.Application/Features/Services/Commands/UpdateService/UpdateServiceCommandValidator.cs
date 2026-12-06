using FluentValidation;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;

namespace Intelibill.Application.Features.Services.Commands.UpdateService;

internal sealed class UpdateServiceCommandValidator : AbstractValidator<UpdateServiceCommand>
{
    public UpdateServiceCommandValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithErrorCode(Errors.Service.NameRequired.Code)
            .MaximumLength(180);

        RuleFor(x => x.Description)
            .MaximumLength(1000);

        RuleFor(x => x.Price)
            .GreaterThan(0m).WithErrorCode(Errors.Service.PriceInvalid.Code);

        RuleFor(x => x.HsnCode)
            .MaximumLength(20)
            .Must(value => value is null || HsnCode.IsWellFormed(value))
            .WithErrorCode(Errors.Service.HsnCodeInvalid.Code)
            .WithMessage(Errors.Service.HsnCodeInvalid.Description)
            .When(x => !string.IsNullOrWhiteSpace(x.HsnCode));

        RuleFor(x => x.TaxRatePercent)
            .InclusiveBetween(0m, 100m).WithErrorCode(Errors.Service.TaxRateInvalid.Code);

        RuleFor(x => x.SupplyClass)
            .IsInEnum()
            .WithErrorCode(Errors.Service.SupplyClassInvalid.Code)
            .WithMessage(Errors.Service.SupplyClassInvalid.Description);
    }
}
