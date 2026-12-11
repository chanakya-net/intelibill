using FluentValidation;
using Intelibill.Application.Common.Gst;
using Intelibill.Domain.ValueObjects;
using DomainErrors = Intelibill.Domain.Common.Errors;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Customers.Commands.AddCustomer;

public sealed class AddCustomerCommandValidator : AbstractValidator<AddCustomerCommand>
{
    public AddCustomerCommandValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .WithErrorCode(Errors.Customer.NameRequired.Code)
            .WithMessage(Errors.Customer.NameRequired.Description)
            .MaximumLength(180);

        RuleFor(x => x.PhoneNumber)
            .NotEmpty()
            .WithErrorCode(Errors.Customer.PhoneNumberRequired.Code)
            .WithMessage(Errors.Customer.PhoneNumberRequired.Description)
            .MaximumLength(32)
            .Matches(@"^\+?[0-9]{7,15}$")
            .WithErrorCode(Errors.Customer.PhoneNumberInvalid.Code)
            .WithMessage(Errors.Customer.PhoneNumberInvalid.Description);

        RuleFor(x => x.Address)
            .MaximumLength(320)
            .When(x => x.Address is not null);

        When(x => x.AlsoAddAsSupplier, () =>
        {
            RuleFor(x => x.Address)
                .NotEmpty()
                .WithErrorCode(Errors.Supplier.AddressRequired.Code)
                .WithMessage(Errors.Supplier.AddressRequired.Description);
            RuleFor(x => x.SupplierCity)
                .NotEmpty()
                .WithErrorCode(Errors.Supplier.CityRequired.Code)
                .WithMessage(Errors.Supplier.CityRequired.Description)
                .MaximumLength(120);
            RuleFor(x => x.SupplierPin)
                .NotEmpty()
                .WithErrorCode(Errors.Supplier.PinRequired.Code)
                .WithMessage(Errors.Supplier.PinRequired.Description)
                .MaximumLength(16);
        });

        RuleFor(x => x.CreditLimit)
            .GreaterThanOrEqualTo(0m)
            .WithErrorCode(Errors.Customer.CreditLimitInvalid.Code)
            .WithMessage(Errors.Customer.CreditLimitInvalid.Description)
            .PrecisionScale(10, 2, ignoreTrailingZeros: true)
            .WithErrorCode(Errors.Customer.CreditLimitInvalid.Code)
            .WithMessage(Errors.Customer.CreditLimitInvalid.Description)
            .LessThanOrEqualTo(99999999.99m)
            .WithErrorCode(Errors.Customer.CreditLimitInvalid.Code)
            .WithMessage(Errors.Customer.CreditLimitInvalid.Description);

        RuleFor(x => x.CreditPolicyMode)
            .IsInEnum()
            .WithErrorCode(DomainErrors.CustomerCredit.PolicyModeInvalid.Code)
            .WithMessage(DomainErrors.CustomerCredit.PolicyModeInvalid.Description);

        RuleFor(x => x.CreditTermsDays)
            .InclusiveBetween(0, Intelibill.Domain.Entities.Customer.MaxCreditTermsDays)
            .When(x => x.CreditTermsDays is not null)
            .WithErrorCode(DomainErrors.CustomerCredit.TermsDaysInvalid.Code)
            .WithMessage(DomainErrors.CustomerCredit.TermsDaysInvalid.Description);

        RuleFor(x => x.CreditLimit)
            .GreaterThan(0m)
            .When(x => x.CreditPolicyMode == Intelibill.Domain.Enums.CreditPolicyMode.Enforced)
            .WithErrorCode(DomainErrors.CustomerCredit.EnforcedPolicyRequiresLimit.Code)
            .WithMessage(DomainErrors.CustomerCredit.EnforcedPolicyRequiresLimit.Description);

        RuleFor(x => x).Custom((command, context) =>
        {
            var registration = CustomerGstRegistration.Validate(command.RegistrationType, command.Gstin, command.StateCode, command.Uin);
            if (registration.IsError)
            {
                PartyGstValidation.AddFailures(context, registration.Errors);
            }
        });
    }
}
