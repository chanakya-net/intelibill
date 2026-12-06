using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Periods.Queries.GetGstReturnPeriod;

public sealed record GetGstReturnPeriodQuery(
    Guid ShopId,
    Guid ActorUserId,
    GstReturnType ReturnType,
    DateOnly PeriodStart);
