using FluentValidation;
using OperationErrors = Intelibill.Application.Common.Errors.Errors.Operation;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using BillErrors = Intelibill.Domain.Common.Errors.SupplierBill;

namespace Intelibill.Application.Features.SupplierBills.Commands;

internal sealed class RecordSupplierBillCommandValidator : AbstractValidator<RecordSupplierBillCommand>
{
    public RecordSupplierBillCommandValidator()
    {
        RuleFor(command => command.Request.OperationKey)
            .Must(key => key?.Trim().Length is > 0 and <= OperationReceipt.MaxKeyLength)
            .WithMessage(OperationErrors.InvalidKey.Description)
            .WithErrorCode(OperationErrors.InvalidKey.Code);

        RuleFor(command => command.Request.SupplierDocumentNumber)
            .Must(number => number?.Trim().Length is > 0 and <= SupplierDocumentNumber.MaxLength)
            .WithMessage(BillErrors.DocumentNumberInvalid.Description)
            .WithErrorCode(BillErrors.DocumentNumberInvalid.Code);

        RuleFor(command => command.Request.Lines)
            .Must(lines => lines is { Count: > 0 and <= 200 } && lines.All(line => line is not null))
            .WithMessage(BillErrors.LinesInvalid.Description)
            .WithErrorCode(BillErrors.LinesInvalid.Code);
    }
}

internal sealed class VoidSupplierBillCommandValidator : AbstractValidator<VoidSupplierBillCommand>
{
    public VoidSupplierBillCommandValidator()
    {
        RuleFor(command => command.Request.OperationKey)
            .Must(key => key?.Trim().Length is > 0 and <= OperationReceipt.MaxKeyLength)
            .WithMessage(OperationErrors.InvalidKey.Description)
            .WithErrorCode(OperationErrors.InvalidKey.Code);

        RuleFor(command => command.Request.Reason)
            .Must(reason => reason?.Trim().Length is >= 3 and <= 255)
            .WithMessage(BillErrors.VoidReasonInvalid.Description)
            .WithErrorCode(BillErrors.VoidReasonInvalid.Code);
    }
}
