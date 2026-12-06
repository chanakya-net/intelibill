using Intelibill.Application.Common.Security;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Periods.Commands.PrepareGstReturn;

public sealed record PrepareGstReturnCommand(
    Guid ShopId,
    Guid ActorUserId,
    GstReturnType ReturnType,
    DateOnly PeriodStart,
    string ExpectedHash,
    string OperationKey,
    SessionClaims? Session);
