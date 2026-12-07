using ErrorOr;
using FluentValidation;
using FluentValidation.Results;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using AppErrors = Intelibill.Application.Common.Errors.Errors;
using DomainErrors = Intelibill.Domain.Common.Errors;

namespace Intelibill.Application.Features.GstReturns.Periods.Services;

internal static class GstReturnValidation
{
    public static IRuleBuilderOptions<T, GstReturnType> MustBeValidReturnType<T>(
        this IRuleBuilder<T, GstReturnType> rule) =>
        rule.Must(Enum.IsDefined)
            .WithErrorCode(AppErrors.GstReturn.ReturnTypeInvalid.Code)
            .WithMessage(AppErrors.GstReturn.ReturnTypeInvalid.Description);

    public static IRuleBuilderOptions<T, DateOnly> MustStartAMonth<T>(this IRuleBuilder<T, DateOnly> rule) =>
        rule.Must(date => date.Day == 1)
            .WithErrorCode(AppErrors.GstReturn.PeriodInvalid.Code)
            .WithMessage(AppErrors.GstReturn.PeriodInvalid.Description);

    public static IRuleBuilderOptions<T, string> MustBeAnOperationKey<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(key => !string.IsNullOrWhiteSpace(key))
            .WithErrorCode(AppErrors.GstReturn.OperationKeyRequired.Code)
            .WithMessage(AppErrors.GstReturn.OperationKeyRequired.Description)
            .Must(key => key is null || key.Trim().Length <= OperationReceipt.MaxKeyLength)
            .WithErrorCode(AppErrors.Operation.InvalidKey.Code)
            .WithMessage(AppErrors.Operation.InvalidKey.Description);

    public static IRuleBuilderOptions<T, string> MustBeAFiguresHash<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(GstArn.IsValidHash)
            .WithErrorCode(DomainErrors.GstReturn.FiguresChanged.Code)
            .WithMessage(DomainErrors.GstReturn.FiguresChanged.Description);

    public static IRuleBuilderOptions<T, string> MustBeAValidArn<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(GstArn.IsValid)
            .WithErrorCode(DomainErrors.GstReturn.ArnInvalid.Code)
            .WithMessage(DomainErrors.GstReturn.ArnInvalid.Description);

    public static List<Error> ToErrors(ValidationResult validation) =>
        validation.Errors
            .Select(failure => string.Equals(
                failure.ErrorCode,
                DomainErrors.GstReturn.FiguresChanged.Code,
                StringComparison.Ordinal)
                ? DomainErrors.GstReturn.FiguresChanged
                : Error.Validation(failure.ErrorCode, failure.ErrorMessage))
            .ToList();
}
