using Intelibill.Application.Common.Security;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Periods.Commands.FileGstReturn;

public sealed record FileGstReturnCommand(
    Guid ShopId,
    Guid ActorUserId,
    GstReturnType ReturnType,
    DateOnly PeriodStart,
    string ExpectedHash,
    string Arn,
    DateOnly FiledOn,
    string OperationKey,
    SessionClaims? Session);
