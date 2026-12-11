using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed record Gstr3bWorksheetDto(
    string Gstin, string Period, DateOnly PeriodStart, DateOnly PeriodEnd, string Status,
    Gstr3bFiguresDto Current, Gstr3bFiguresDto? Prepared, Gstr3bFiguresDto? Filed,
    string? PreparedHash, string? FiledHash, bool ChangedSinceFiling, bool CanPrepare, bool CanFile);

public sealed record Gstr3bFiguresDto(
    string FiguresHash, IReadOnlyList<Gstr3bRowDto> Rows, IReadOnlyList<Gstr3bPosRowDto> PosRows,
    IReadOnlyList<Gstr3bAdjustmentDto> Adjustments, IReadOnlyList<Gstr3bChecklistItemDto> Checklist, string Gstr1Source,
    IReadOnlyList<Gstr3bStatementDto> Statements, Gstr3bAmounts OnlyInBooks, Gstr3bAmounts OpenCases,
    Gstr3bAmounts UnregisteredRcm, IReadOnlyList<Gstr3bReclaimSuggestionDto> ReclaimSuggestions,
    IReadOnlyList<Gstr3bRcmReferenceDto> RcmReferences, decimal DifferenceThreshold = 1m,
    IReadOnlyList<Gstr3bRcmDocumentDto>? RcmDocuments = null, Gstr3bAmounts HeldItc = default,
    IReadOnlyList<Gstr3bClaimDto>? ClaimedCredits = null);

public sealed record Gstr3bRowDto(
    string Code, Gstr3bAmounts? Books, Gstr3bAmounts? AutoPopulated, Gstr3bAmounts? Difference,
    bool HasDifference, IReadOnlyList<string> AllowedBases, decimal? IntrastateValue = null);

public sealed record Gstr3bPosRowDto(
    string PlaceOfSupply, string BuyerType, Gstr3bAmounts Books, Gstr3bAmounts? AutoPopulated,
    Gstr3bAmounts? Difference, bool HasDifference);

public sealed record Gstr3bChecklistItemDto(string Code, int Count);

public sealed record Gstr3bStatementDto(string Period, int Version, DateOnly? GeneratedOn);

public sealed record Gstr3bReclaimSuggestionDto(
    Guid CaseId, Guid? BillId, string? SupplierGstin, string DocumentNumber, Gstr3bAmounts Amounts);

public sealed record Gstr3bRcmReferenceDto(string DocumentNumber, bool MissingNumber, bool MissingDate);

public sealed record Gstr3bClaimDto(Guid BillId, Gstr3bAmounts Amounts);

public sealed record Gstr3bRcmDocumentDto(Guid Id, string DocumentNumber, DateOnly DocumentDate);

public sealed record Gstr3bAdjustmentDto(
    Guid Id, string Row, string Basis, Gstr3bAmounts Amounts, string Reason, Guid CreatedBy,
    DateTimeOffset CreatedAt, Guid? ReversesAdjustmentId, Guid? RcmDocumentId = null, string? OffsetReference = null)
{
#pragma warning disable CA1062 // An explicit null guard on adjustment would change exception behavior.
    public static Gstr3bAdjustmentDto From(Gstr3bAdjustment adjustment) =>
        new(adjustment.Id, adjustment.Row.ToString(), adjustment.Basis.ToString(), adjustment.Amounts,
            adjustment.Reason, adjustment.CreatedBy, adjustment.CreatedAt, adjustment.ReversesAdjustmentId,
            adjustment.RcmDocumentId, adjustment.OffsetReference);
#pragma warning restore CA1062
}
