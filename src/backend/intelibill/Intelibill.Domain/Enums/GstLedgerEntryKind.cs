namespace Intelibill.Domain.Enums;

/// <summary>Distinguishes original GST ledger rows from append-only cancellation rows that negate them.</summary>
public enum GstLedgerEntryKind
{
    Original = 1,
    Cancellation = 2,
}
