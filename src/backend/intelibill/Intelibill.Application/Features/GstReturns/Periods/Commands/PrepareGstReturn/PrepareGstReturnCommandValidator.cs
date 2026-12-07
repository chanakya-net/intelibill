using FluentValidation;
using Intelibill.Application.Features.GstReturns.Periods.Services;

namespace Intelibill.Application.Features.GstReturns.Periods.Commands.PrepareGstReturn;

internal sealed class PrepareGstReturnCommandValidator : AbstractValidator<PrepareGstReturnCommand>
{
    public PrepareGstReturnCommandValidator()
    {
        RuleFor(x => x.ReturnType).MustBeValidReturnType();
        RuleFor(x => x.PeriodStart).MustStartAMonth();
        RuleFor(x => x.ExpectedHash).MustBeAFiguresHash();
        RuleFor(x => x.OperationKey).MustBeAnOperationKey();
    }
}
