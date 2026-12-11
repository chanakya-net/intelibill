using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>
/// Enforces PR 7 per-sellable GST approval on converted shops before pricing, numbering or stock writes.
/// </summary>
internal static class SaleLineGstReview
{
    internal static Error? Check(
        int? gstConversionRevision,
        SalesGstMode mode,
        IReadOnlyList<ValidatedSaleLine> validatedLines)
    {
        if (gstConversionRevision is not { } requiredRevision
            || mode is not (SalesGstMode.Regular or SalesGstMode.Composition))
        {
            return null;
        }

        var pending = new List<AffectedSaleLine>();
        for (var i = 0; i < validatedLines.Count; i++)
        {
            var line = validatedLines[i];
            var approvedRevision = line.LineType == SaleLineType.Service
                ? line.Service?.SalesGstApprovedRevision
                : line.Item?.SalesGstApprovedRevision;
            if (approvedRevision.HasValue && approvedRevision.Value >= requiredRevision)
            {
                continue;
            }

            var name = line.LineType == SaleLineType.Service
                ? line.Service?.Name ?? line.Command.ItemName
                : line.Item?.Name ?? line.Command.ItemName;
            var code = line.LineType == SaleLineType.Service
                ? line.Service?.Code ?? string.Empty
                : line.Item?.Barcode ?? line.Command.Barcode;
            pending.Add(new AffectedSaleLine(i + 1, name, code));
        }

        return pending.Count > 0 ? Errors.Sale.GstReviewRequired.WithAffectedLines(pending) : null;
    }
}
