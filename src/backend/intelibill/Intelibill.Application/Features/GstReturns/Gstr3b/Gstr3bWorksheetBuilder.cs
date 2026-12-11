using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed class Gstr3bOptions
{
    public decimal DifferenceThreshold { get; init; } = 1m;
}

public sealed class Gstr3bWorksheetBuilder(IOptions<Gstr3bOptions> options)
{
#pragma warning disable CA1062 // An explicit null guard on source would change exception behavior.
    public Gstr3bFiguresDto Build(Gstr3bSources source)
    {
        var rows = new List<Gstr3bRowDto>();
        var outward = source.Outward;
        var comparison = source.OutwardComparison;
        var auto = comparison.Source != "Missing";
        var rcm = Sum(source.Inward.Where(item => item.ReverseCharge).Select(item => item.Amounts));
        var unregisteredRcm = Sum(source.Inward.Where(item => item.ReverseCharge
            && item.SupplierType == SupplierRegistrationType.Unregistered).Select(item => item.Amounts));

        rows.Add(Row(Gstr3bRowCode.R31a, Sum(outward.Where(IsTaxable).Select(item => item.Amounts)),
            auto ? comparison.Taxable : null));
        rows.Add(Row(Gstr3bRowCode.R31b, default(Gstr3bAmounts), auto ? default(Gstr3bAmounts) : null));
        rows.Add(Row(Gstr3bRowCode.R31c, ValueOnly(outward.Where(x => x.SupplyClass is GstSupplyClass.NilRated or GstSupplyClass.Exempt)
            .Sum(x => x.Amounts.TaxableValue)), auto ? ValueOnly(comparison.NilAndExempt) : null));
        rows.Add(Row(Gstr3bRowCode.R31d, rcm, Gstr3bPortalRows.ReverseChargeLiability(source.InwardComparison.Portal)));
        rows.Add(Row(Gstr3bRowCode.R31e, ValueOnly(outward.Where(x => x.SupplyClass == GstSupplyClass.NonGst)
            .Sum(x => x.Amounts.TaxableValue)), auto ? ValueOnly(comparison.NonGst) : null));
        rows.Add(Row(Gstr3bRowCode.R311i, default(Gstr3bAmounts)));
        rows.Add(Row(Gstr3bRowCode.R311ii, default(Gstr3bAmounts)));
        var posRows = BuildPosRows(source);
        var hasPosComparison = auto && !comparison.RegisteredPosUnavailable;
        rows.Add(Row(Gstr3bRowCode.R32, Sum(posRows.Select(item => item.Books)),
            hasPosComparison ? Sum(posRows.Select(item => item.AutoPopulated.GetValueOrDefault())) : null));
        var credit = Gstr3bRcmCredit.Read(source);
        AddItcRows(source, credit, rows);
        AddInwardValueRows(source.Inward, rows);
        rows.Add(Row(Gstr3bRowCode.R51, null));
        rows.Add(Row(Gstr3bRowCode.R61, null));

        return new Gstr3bFiguresDto(string.Empty, rows, posRows, source.Adjustments.Select(Gstr3bAdjustmentDto.From).ToArray(),
            Gstr3bReadiness.Build(source, credit), comparison.Source, source.InwardComparison.Statement is { } statement ? [statement] : [],
            source.Cases.OnlyInBooks, source.Cases.OpenAmounts, unregisteredRcm, source.Cases.ReclaimSuggestions,
            source.Cases.RcmReferences, options.Value.DifferenceThreshold, source.RcmDocuments ?? [],
            source.InwardComparison.HeldItc, source.InwardComparison.ClaimedCredits ?? []);
    }
#pragma warning restore CA1062

    private void AddItcRows(Gstr3bSources source, Gstr3bRcmCredit rcm, List<Gstr3bRowDto> rows)
    {
        var comparison = source.InwardComparison;
        var portal = Gstr3bPortalRows.Itc(comparison.Portal);
        var manual = source.Adjustments.ToLookup(adjustment => adjustment.Row);
        Gstr3bAmounts Effective(Gstr3bRowCode row) => TaxOnly(Sum(manual[row].Select(item => item.EffectiveAmounts)));

        var reclaim = Effective(Gstr3bRowCode.R4A5);
        var gross = TaxOnly(comparison.EligibleClaims + comparison.PermanentReversals + comparison.DeferredCredit) + reclaim;
        var permanent = TaxOnly(comparison.PermanentReversals) + Effective(Gstr3bRowCode.R4B1);
        // Credit claimed in a filed return for a bill since voided is taken back in 4B(2) "Others". 4B(1) is limited
        // to rules 38, 42 and 43 and section 17(5), and a cancelled document is none of those. The amount is not
        // added to 4A(5), which already carried it in the earlier return, and it must not be reclaimed through 4D(1).
        var temporary = TaxOnly(comparison.DeferredCredit) + Effective(Gstr3bRowCode.R4B2) + TaxOnly(source.VoidedClaimReversals);
        rows.Add(Row(Gstr3bRowCode.R4A1, default(Gstr3bAmounts), portal.ImportGoods));
        rows.Add(Row(Gstr3bRowCode.R4A2, default(Gstr3bAmounts)));
        rows.Add(Row(Gstr3bRowCode.R4A3, rcm.Claimed, portal.ReverseCharge));
        rows.Add(Row(Gstr3bRowCode.R4A4, default(Gstr3bAmounts), portal.Isd));
        rows.Add(Row(Gstr3bRowCode.R4A5, gross, portal.Ordinary));
        rows.Add(Row(Gstr3bRowCode.R4B1, permanent));
        rows.Add(Row(Gstr3bRowCode.R4B2, temporary, portal.Reversal));
        rows.Add(Row(Gstr3bRowCode.R4C, rcm.Claimed + gross - permanent - temporary, portal.Net));
        rows.Add(Row(Gstr3bRowCode.R4D1, reclaim));
        rows.Add(Row(Gstr3bRowCode.R4D2, Effective(Gstr3bRowCode.R4D2), portal.Ineligible));
    }

    private void AddInwardValueRows(IReadOnlyList<Gstr3bInward> inward, List<Gstr3bRowDto> rows)
    {
        var reduced = inward.Where(item => item.SupplyClass != GstSupplyClass.NonGst && !item.ReverseCharge
            && (item.SupplierType == SupplierRegistrationType.Composition
                || item.SupplyClass is GstSupplyClass.Exempt or GstSupplyClass.NilRated));
        var nonGst = inward.Where(item => item.SupplyClass == GstSupplyClass.NonGst);
        rows.Add(InwardValueRow(Gstr3bRowCode.R5CompExemptNil, reduced));
        rows.Add(InwardValueRow(Gstr3bRowCode.R5NonGst, nonGst));
    }

    private Gstr3bRowDto InwardValueRow(Gstr3bRowCode code, IEnumerable<Gstr3bInward> items)
    {
        var groups = items.ToLookup(item => item.Interstate);
        return Row(code, ValueOnly(groups[true].Sum(item => item.Amounts.TaxableValue))) with
        {
            IntrastateValue = Round(groups[false].Sum(item => item.Amounts.TaxableValue)),
        };
    }

    private Gstr3bPosRowDto[] BuildPosRows(Gstr3bSources source)
    {
        var outward = source.Outward.Where(item => IsTaxable(item) && item.PlaceOfSupply.Length > 0
            && IsReportedRecipient(item.BuyerType))
            .GroupBy(item => (item.PlaceOfSupply, item.BuyerType))
            .ToDictionary(group => group.Key, group => Sum(group.Select(item => PosOnly(item.Amounts))));
        var comparison = source.OutwardComparison;
        var registered = comparison.RegisteredPos
            ?? new Dictionary<(string PlaceOfSupply, GstBuyerRegistrationType BuyerType), Gstr3bAmounts>();
        return outward.Keys.Concat(comparison.UnregisteredPos.Keys.Select(pos => (pos, GstBuyerRegistrationType.Unregistered)))
            .Concat(registered.Keys)
            .Distinct()
            .OrderBy(key => key.Item1, StringComparer.Ordinal)
            .ThenBy(key => key.Item2)
            .Select(key =>
            {
                var books = Round(outward.GetValueOrDefault(key));
                var isUnregistered = key.Item2 == GstBuyerRegistrationType.Unregistered;
                var comparable = comparison.Source != "Missing" && (isUnregistered || !comparison.RegisteredPosUnavailable);
                var reported = isUnregistered
                    ? comparison.UnregisteredPos.GetValueOrDefault(key.Item1)
                    : registered.GetValueOrDefault(key);
                Gstr3bAmounts? portal = comparable ? Round(reported) : null;
                var difference = books - portal;
                return new Gstr3bPosRowDto(key.Item1, key.Item2.ToString(), books, portal, difference, HasDifference(difference));
            }).ToArray();
    }

    private Gstr3bRowDto Row(Gstr3bRowCode code, Gstr3bAmounts? books, Gstr3bAmounts? portal = null)
    {
        var displayBooks = books is { } b ? Round(b) : (Gstr3bAmounts?)null;
        var displayPortal = portal is { } p ? Round(p) : (Gstr3bAmounts?)null;
        var difference = displayBooks - displayPortal;
        return new Gstr3bRowDto(code.ToString(), displayBooks, displayPortal, difference, HasDifference(difference),
            Gstr3bAdjustmentRules.BasesFor(code).Select(basis => basis.ToString()).ToArray());
    }

    private bool HasDifference(Gstr3bAmounts? value) =>
        value is { } amount && (Math.Abs(amount.TaxableValue) > options.Value.DifferenceThreshold
            || Math.Abs(amount.Igst) > options.Value.DifferenceThreshold || Math.Abs(amount.Cgst) > options.Value.DifferenceThreshold
            || Math.Abs(amount.Sgst) > options.Value.DifferenceThreshold || Math.Abs(amount.Cess) > options.Value.DifferenceThreshold);

    private static bool IsTaxable(Gstr3bOutward item) => item.Taxable && !item.ReverseCharge;
    private static bool IsReportedRecipient(GstBuyerRegistrationType type) =>
        type is GstBuyerRegistrationType.Unregistered or GstBuyerRegistrationType.Composition or GstBuyerRegistrationType.Uin;

    private static Gstr3bAmounts Round(Gstr3bAmounts value) =>
        new(Round(value.TaxableValue), Round(value.Igst), Round(value.Cgst), Round(value.Sgst), Round(value.Cess));
    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    private static Gstr3bAmounts PosOnly(Gstr3bAmounts amount) => new(amount.TaxableValue, amount.Igst, 0, 0, 0);
    private static Gstr3bAmounts ValueOnly(decimal value) => new(value, 0, 0, 0, 0);
    internal static Gstr3bAmounts TaxOnly(Gstr3bAmounts amount) => amount with { TaxableValue = 0 };
    internal static Gstr3bAmounts Sum(IEnumerable<Gstr3bAmounts> amounts) => amounts.Aggregate(default(Gstr3bAmounts), (a, b) => a + b);
}
