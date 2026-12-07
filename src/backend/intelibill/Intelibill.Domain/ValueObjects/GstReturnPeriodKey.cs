using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

/// <summary>Unique identity and derived bounds of one GST return period for a shop's GSTIN.</summary>
public sealed record GstReturnPeriodKey(
    Guid ShopId,
    string Gstin,
    GstReturnType ReturnType,
    GstPeriodKind PeriodKind,
    DateOnly PeriodStart,
    DateOnly PeriodEnd);
