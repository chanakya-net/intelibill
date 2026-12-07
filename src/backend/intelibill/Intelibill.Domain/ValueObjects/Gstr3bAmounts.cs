namespace Intelibill.Domain.ValueObjects;

public readonly record struct Gstr3bAmounts(decimal TaxableValue, decimal Igst, decimal Cgst, decimal Sgst, decimal Cess)
{
    public static Gstr3bAmounts operator +(Gstr3bAmounts left, Gstr3bAmounts right) =>
        new(left.TaxableValue + right.TaxableValue, left.Igst + right.Igst,
            left.Cgst + right.Cgst, left.Sgst + right.Sgst, left.Cess + right.Cess);

    public static Gstr3bAmounts operator -(Gstr3bAmounts left, Gstr3bAmounts right) =>
        new(left.TaxableValue - right.TaxableValue, left.Igst - right.Igst,
            left.Cgst - right.Cgst, left.Sgst - right.Sgst, left.Cess - right.Cess);
}
