namespace Intelibill.Domain.ValueObjects;

public readonly record struct Gstr2bAmounts(decimal TaxableValue, decimal Igst, decimal Cgst, decimal Sgst, decimal Cess);
