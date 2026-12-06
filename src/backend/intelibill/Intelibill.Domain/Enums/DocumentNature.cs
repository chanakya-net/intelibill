namespace Intelibill.Domain.Enums;

/// <summary>Distinguishes document series natures on the numbering authority.</summary>
public enum DocumentNature
{
    Invoice = 0,
    CreditNote = 1,
    // DebitNote = 2 reserved for phase 2.
}
