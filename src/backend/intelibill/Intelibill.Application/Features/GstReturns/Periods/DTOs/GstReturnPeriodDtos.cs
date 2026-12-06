using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Periods.DTOs;

public sealed record GstReturnPeriodSummaryDto(
    GstReturnType ReturnType,
    GstPeriodKind PeriodKind,
    string Period,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    GstReturnStatus Status,
    DateTimeOffset? PreparedAt,
    string? PreparedHash,
    DateTimeOffset? FiledAt,
    DateOnly? FiledOn,
    string? Arn,
    string? FiledHash,
    int CarriedForwardCount);

public sealed record GstReturnPeriodsOverviewDto(
    int FiscalYear,
    bool Applicable,
    TaxRegime TaxRegime,
    string? Gstin,
    GstFilingFrequency? FilingFrequency,
    IReadOnlyList<GstReturnPeriodSummaryDto> Periods);

public sealed record GstReturnPeriodEventDto(
    Guid Id,
    GstReturnEventAction Action,
    string? Hash,
    string? Arn,
    string? Reason,
    Guid ActorUserId,
    DateTimeOffset OccurredAt);

public sealed record GstReturnPeriodDetailDto(
    GstReturnType ReturnType,
    GstPeriodKind PeriodKind,
    string Period,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    GstReturnStatus Status,
    DateTimeOffset? PreparedAt,
    string? PreparedHash,
    DateTimeOffset? FiledAt,
    DateOnly? FiledOn,
    string? Arn,
    string? FiledHash,
    int CarriedForwardCount,
    string Gstin,
    IReadOnlyList<GstReturnPeriodEventDto> Events);
