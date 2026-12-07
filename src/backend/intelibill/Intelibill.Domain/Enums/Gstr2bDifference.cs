namespace Intelibill.Domain.Enums;

[Flags]
public enum Gstr2bDifference
{
    None = 0,
    Date = 1,
    Taxable = 2,
    Igst = 4,
    Cgst = 8,
    Sgst = 16,
    Cess = 32,
    PlaceOfSupply = 64,
    ReverseCharge = 128,
    DocumentValue = 256,
}
