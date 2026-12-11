using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Application.Features.GstReturns.Periods.Services;

namespace Intelibill.Application.Features.GstReturns.Periods.Commands.FileGstReturn;

/// <summary>
/// Marks a prepared GST return period as filed with its portal ARN, freezing its canonical figures
/// and closing its covered posting months (for GSTR-1 and GSTR-3B; IFF leaves posting months open).
/// </summary>
public sealed class FileGstReturnCommandHandler(GstReturnTransitionRunner runner)
{
    private static readonly FileGstReturnCommandValidator Validator = new();

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<GstReturnPeriodDetailDto>> HandleAsync(
        FileGstReturnCommand command,
        CancellationToken cancellationToken)
    {
        var validation = Validator.Validate(command);
        if (!validation.IsValid)
        {
            return GstReturnValidation.ToErrors(validation);
        }

        return await runner.FileAsync(
            command.ShopId,
            command.ActorUserId,
            command.ReturnType,
            command.PeriodStart,
            command.ExpectedHash,
            command.Arn,
            command.FiledOn,
            command.OperationKey,
            command.Session,
            cancellationToken);
    }
#pragma warning restore CA1062
}
