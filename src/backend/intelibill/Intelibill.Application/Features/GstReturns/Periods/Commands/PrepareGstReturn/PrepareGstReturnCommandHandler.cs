using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Application.Features.GstReturns.Periods.Services;

namespace Intelibill.Application.Features.GstReturns.Periods.Commands.PrepareGstReturn;

/// <summary>Prepares a finished GST return period by locking its figures hash. Owner only, idempotent.</summary>
public sealed class PrepareGstReturnCommandHandler(GstReturnTransitionRunner runner)
{
    private static readonly PrepareGstReturnCommandValidator Validator = new();

#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.SourceCorrection)]
    public async Task<ErrorOr<GstReturnPeriodDetailDto>> HandleAsync(
        PrepareGstReturnCommand command,
        CancellationToken cancellationToken)
    {
        var validation = Validator.Validate(command);
        if (!validation.IsValid)
        {
            return GstReturnValidation.ToErrors(validation);
        }

        return await runner.PrepareAsync(
            command.ShopId,
            command.ActorUserId,
            command.ReturnType,
            command.PeriodStart,
            command.ExpectedHash,
            command.OperationKey,
            command.Session,
            cancellationToken);
    }
#pragma warning restore CA1062
}
