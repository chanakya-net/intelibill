namespace Intelibill.Application.Features.GstReturns.Periods.Queries.GetGstReturnPeriods;

public sealed record GetGstReturnPeriodsQuery(
    Guid ShopId,
    Guid ActorUserId,
    int FiscalYearStart);
