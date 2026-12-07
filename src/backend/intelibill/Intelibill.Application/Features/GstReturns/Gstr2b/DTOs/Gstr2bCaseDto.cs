using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.DTOs;

public sealed record Gstr2bCaseDto(
    Guid Id,
    string Period,
    string MatchKey,
    Gstr2bCaseStatus Status,
    Gstr2bMatchOutcome Outcome,
    Guid? LineId,
    Guid? SupplierBillId,
    string? SupplierGstin,
    uint Version,
    Gstr2bCaseAction? Resolution,
    string? Reason,
    bool SupplierFlagged,
    Gstr2bIneligibilityReason? IneligibilityReason,
    string? DeferredToPeriod,
    Guid? LinkedSupplierBillId)
{
    public Gstr2bDocumentDto? Portal { get; init; }
    public Gstr2bDocumentDto? Books { get; init; }
    public Gstr2bDifference Differences { get; init; }
    public Gstr2bMoneyDto? Deltas { get; init; }
    public IReadOnlyList<Gstr2bCaseAction> AvailableActions { get; init; } = [];
    public IReadOnlyList<Gstr2bCaseEventDto> Events { get; init; } = [];
    public IReadOnlyList<Gstr2bDocumentDto> PortalChoices { get; init; } = [];
    public bool IsCurrent { get; init; }

    internal static Gstr2bCaseDto From(Gstr2bMatchCase item) =>
        new(item.Id, item.ReturnPeriod.ToString(), item.MatchKey, item.Status, item.CurrentOutcome,
            item.Gstr2bLineId, item.SupplierBillId, item.SupplierGstin, item.Version, item.Resolution,
            item.ResolutionReason, item.SupplierFlagged, item.IneligibilityReason, item.DeferredToPeriod?.ToString(),
            item.LinkedSupplierBillId)
        {
            IsCurrent = item.IsCurrent,
        };
}

public sealed record Gstr2bCaseEventDto(
    Guid Id,
    Gstr2bCaseAction Action,
    Gstr2bCaseStatus FromStatus,
    Gstr2bCaseStatus ToStatus,
    string? Reason,
    Guid ActorUserId,
    DateTimeOffset OccurredAt,
    Guid? LinkedSupplierBillId,
    Guid? LinkedGstr2bLineId)
{
    internal static Gstr2bCaseEventDto From(Gstr2bMatchCaseEvent item) =>
        new(item.Id, item.Action, item.FromStatus, item.ToStatus, item.Reason, item.ActorUserId, item.OccurredAt,
            item.LinkedSupplierBillId, item.LinkedGstr2bLineId);
}
