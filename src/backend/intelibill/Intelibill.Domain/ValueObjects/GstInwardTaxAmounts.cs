namespace Intelibill.Domain.ValueObjects;

public readonly record struct GstInwardTaxAmounts(decimal Igst, decimal Cgst, decimal SgstUtgst, decimal Cess)
{
    public decimal GstTotal => Igst + Cgst + SgstUtgst;
    public decimal Total => GstTotal + Cess;
}
