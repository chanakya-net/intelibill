using FluentValidation;
using Intelibill.Application.Features.GstReturns.Periods.Services;

namespace Intelibill.Application.Features.GstReturns.Periods.Commands.FileGstReturn;

internal sealed class FileGstReturnCommandValidator : AbstractValidator<FileGstReturnCommand>
{
    public FileGstReturnCommandValidator()
    {
        RuleFor(x => x.ReturnType).MustBeValidReturnType();
        RuleFor(x => x.PeriodStart).MustStartAMonth();
        RuleFor(x => x.ExpectedHash).MustBeAFiguresHash();
        RuleFor(x => x.Arn).MustBeAValidArn();
        RuleFor(x => x.OperationKey).MustBeAnOperationKey();
    }
}
