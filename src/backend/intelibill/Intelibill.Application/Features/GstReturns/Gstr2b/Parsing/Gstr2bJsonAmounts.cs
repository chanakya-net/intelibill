using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using static Intelibill.Application.Features.GstReturns.Gstr2b.Parsing.Gstr2bJsonFields;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;

internal static class Gstr2bJsonAmounts
{
    public static Gstr2bAmounts Read(JsonElement document, Gstr2bSection section)
    {
        var totals = ReadHeads(document);
        var detail = ReadItemAmounts(document, section, totals);
        if (detail is { } itemTotals)
        {
            if (!totals.AgreesWith(itemTotals) || !AreValid(itemTotals))
            {
                throw new Gstr2bJsonFieldException("items.amounts");
            }

            return itemTotals;
        }

        if ((totals.Taxable is null && RequiresTaxableValue(section)) || !totals.HasTax)
        {
            throw new Gstr2bJsonFieldException("amounts");
        }

        return totals.ToAmounts();
    }

    public static bool AreValid(Gstr2bAmounts amounts) =>
        IsValidAmount(amounts.TaxableValue)
        && IsValidAmount(amounts.Igst)
        && IsValidAmount(amounts.Cgst)
        && IsValidAmount(amounts.Sgst)
        && IsValidAmount(amounts.Cess);

    private static Gstr2bAmounts? ReadItemAmounts(JsonElement document, Gstr2bSection section, Heads totals)
    {
        var flat = Field(document, "items");
        var nested = Field(document, "itms");
        if (flat.ValueKind == JsonValueKind.Undefined && nested.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        if (flat.ValueKind != JsonValueKind.Undefined && nested.ValueKind != JsonValueKind.Undefined)
        {
            throw new Gstr2bJsonFieldException("items");
        }

        var items = flat.ValueKind == JsonValueKind.Undefined ? nested : flat;
        var rows = ReadArray(items, "items");
        if (items.GetArrayLength() == 0)
        {
            return null;
        }

        Gstr2bAmounts sum = default;
        foreach (var item in rows)
        {
            var itemObject = RequireObject(item, "item");
            var nestedFields = Field(itemObject, "itm_det");
            var row = nestedFields.ValueKind == JsonValueKind.Undefined ? itemObject : RequireObject(nestedFields, "itm_det");
            var heads = ReadHeads(row);
            ValidateItem(row, heads, section, totals);
            var amounts = heads.ToAmounts();
            sum = new Gstr2bAmounts(
                sum.TaxableValue + amounts.TaxableValue,
                sum.Igst + amounts.Igst,
                sum.Cgst + amounts.Cgst,
                sum.Sgst + amounts.Sgst,
                sum.Cess + amounts.Cess);
        }

        return sum;
    }

    private static void ValidateItem(JsonElement row, Heads heads, Gstr2bSection section, Heads totals)
    {
        if (heads.Taxable is null && RequiresTaxableValue(section))
        {
            throw new Gstr2bJsonFieldException("item.txval");
        }

        // Amounts are non-negative, so an explicit zero document total proves that head is zero for each item.
        if (!heads.HasTax && !totals.AllTaxZero && heads.Taxable != 0m && Money(row, "rt") != 0m)
        {
            throw new Gstr2bJsonFieldException("item.amounts");
        }

        if (section is Gstr2bSection.B2b or Gstr2bSection.B2ba or Gstr2bSection.Cdnr or Gstr2bSection.Cdnra
            && (heads.Cgst > 0m && heads.Sgst is null && totals.Sgst != 0m
                || heads.Sgst > 0m && heads.Cgst is null && totals.Cgst != 0m))
        {
            throw new Gstr2bJsonFieldException("item.amounts");
        }
    }

    private static bool RequiresTaxableValue(Gstr2bSection section) => section is not (Gstr2bSection.Isd or Gstr2bSection.Isda);

    private static Heads ReadHeads(JsonElement row) =>
        new(Money(row, "txval"), Money(row, "igst", "iamt"), Money(row, "cgst", "camt"),
            Money(row, "sgst", "samt"), Money(row, "cess", "csamt"));

    private readonly record struct Heads(decimal? Taxable, decimal? Igst, decimal? Cgst, decimal? Sgst, decimal? Cess)
    {
        public bool HasTax => Igst.HasValue || Cgst.HasValue || Sgst.HasValue || Cess.HasValue;

        public bool AllTaxZero => Igst == 0m && Cgst == 0m && Sgst == 0m && Cess == 0m;

        public Gstr2bAmounts ToAmounts() => new(
            Taxable.GetValueOrDefault(),
            Igst.GetValueOrDefault(),
            Cgst.GetValueOrDefault(),
            Sgst.GetValueOrDefault(),
            Cess.GetValueOrDefault());

        public bool AgreesWith(Gstr2bAmounts detail) =>
            Agrees(Taxable, detail.TaxableValue)
            && Agrees(Igst, detail.Igst)
            && Agrees(Cgst, detail.Cgst)
            && Agrees(Sgst, detail.Sgst)
            && Agrees(Cess, detail.Cess);

        private static bool Agrees(decimal? stated, decimal detail) => !stated.HasValue || stated.Value == detail;
    }
}
