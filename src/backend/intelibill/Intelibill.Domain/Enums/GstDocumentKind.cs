namespace Intelibill.Domain.Enums;

/// <summary>Kind of GST document recorded in the outward/inward ledger.</summary>
public enum GstDocumentKind
{
    Invoice = 1,
    CreditNote = 2,
    DebitNote = 3,
}
