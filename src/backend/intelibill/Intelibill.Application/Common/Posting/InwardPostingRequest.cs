using ErrorOr;
using GstReturnErrors = Intelibill.Application.Common.Errors.Errors.GstReturn;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Common.Posting;

/// <summary>
/// The business dates and recipient registrations affected by an inward write. A null
/// <see cref="RecipientGstins"/> resolves the shop's current registration; an empty collection writes no new GST row.
/// </summary>
public sealed record InwardPostingRequest(
    DateOnly BusinessDate,
    IReadOnlyCollection<DateOnly>? AdditionalBusinessDates = null,
    IReadOnlyCollection<string>? RecipientGstins = null,
    InwardGstReversal? Reversal = null);

/// <summary>A correction must reverse its original inward fact in the same reporting month.</summary>
public sealed record InwardGstReversal(string? RecipientGstin, GstReturnMonth ReturnMonth);

public sealed record InwardGstReporting(
    GstReturnMonth NaturalMonth,
    IReadOnlyDictionary<string, GstReturnMonth> RecipientMonths)
{
    public static InwardGstReporting Natural(DateOnly date) => new(GstReturnMonth.Of(date), new Dictionary<string, GstReturnMonth>());

    public ErrorOr<GstReturnMonth> For(string? gstin) =>
        gstin is null ? NaturalMonth : RecipientMonths.TryGetValue(gstin, out var month) ? month : GstReturnErrors.Busy;
}
