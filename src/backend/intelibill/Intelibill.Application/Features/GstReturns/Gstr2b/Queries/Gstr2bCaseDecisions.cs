using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Queries;

internal sealed class Gstr2bCaseDecisions
{
    private readonly Dictionary<string, Gstr2bMatchCase> byKey;
    private readonly ILookup<Guid?, Gstr2bMatchCase> exclusionsByLine;
    private readonly ILookup<Guid?, Gstr2bMatchCase> exclusionsByBill;

    public Gstr2bCaseDecisions(IReadOnlyList<Gstr2bMatchCase> cases)
    {
        byKey = cases.ToDictionary(item => item.MatchKey, StringComparer.Ordinal);
        var excluded = cases.Where(item => IsExclusion(item)).OrderBy(item => item.Resolution).ToArray();
        exclusionsByLine = excluded.ToLookup(item => item.Gstr2bLineId);
        exclusionsByBill = excluded.ToLookup(item => item.SupplierBillId);
    }

    public Gstr2bMatchCase? For(Gstr2bMatch match)
    {
        var original = byKey.GetValueOrDefault(match.MatchKey);
        if (original is not null && IsExclusion(original))
        {
            return original;
        }

        var lineExclusion = match.Gstr2bLineId is { } line ? exclusionsByLine[line].FirstOrDefault() : null;
        var bookExclusion = match.SupplierBillId is { } bill ? exclusionsByBill[bill].FirstOrDefault() : null;
        return lineExclusion ?? bookExclusion ?? original;
    }

    private static bool IsExclusion(Gstr2bMatchCase item) =>
        item.Resolution is Gstr2bCaseAction.MarkIneligible or Gstr2bCaseAction.Defer;
}
