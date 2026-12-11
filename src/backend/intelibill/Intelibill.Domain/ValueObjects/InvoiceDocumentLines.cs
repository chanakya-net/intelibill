using Intelibill.Domain.Enums;

namespace Intelibill.Domain.ValueObjects;

/// <summary>Reads supply classification from issued invoice snapshots across v2 and v3 formats.</summary>
public static class InvoiceDocumentLines
{
    public static GstSupplyClass SupplyClassOf(IssuedInvoiceSnapshot document, InvoiceDocumentLine line)
    {
        if (document.Version >= 3 && line.SupplyClass is { } supplyClass)
        {
            return supplyClass;
        }

        return line.IsExempt ? GstSupplyClass.Exempt : GstSupplyClass.Taxable;
    }

    /// <summary>True when a pre-v3 0% line cannot distinguish nil-rated, exempt, and non-GST supplies.</summary>
    public static bool NeedsClassReview(IssuedInvoiceSnapshot document, InvoiceDocumentLine line) =>
        document.Version < 3 && line.IsExempt;
}
