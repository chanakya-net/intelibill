using System.Globalization;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

public readonly record struct Gstr2bDocumentKey(string SupplierGstin, string Kind, string NumberKey, int FiscalYearStart)
{
    public const int MaxLength = 80;

    public static Gstr2bDocumentKey Create(string gstin, Gstr2bDocumentKind kind, string rawNumber, DateOnly date) =>
        new(Gstin.Normalize(gstin) ?? string.Empty, Family(kind), NormalizeNumber(rawNumber),
            GstInwardDocumentFacts.FiscalYearStart(date).Year);

    public static string NormalizeNumber(string number) => SupplierDocumentNumber.Normalize(number);

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{SupplierGstin}|{Kind}|{NumberKey}|{FiscalYearStart}");

    private static string Family(Gstr2bDocumentKind kind) =>
        kind switch
        {
            Gstr2bDocumentKind.Invoice => "I",
            Gstr2bDocumentKind.CreditNote => "C",
            Gstr2bDocumentKind.DebitNote => "D",
            Gstr2bDocumentKind.IsdDocument => "S",
            Gstr2bDocumentKind.BillOfEntry => "E",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
}
