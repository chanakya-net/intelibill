namespace Intelibill.Domain.Enums;

/// <summary>How GST treats a supply. Taxable lines carry a rate above zero; the others carry none.</summary>
public enum GstSupplyClass
{
    Taxable = 1,
    NilRated = 2,
    Exempt = 3,
    NonGst = 4,
}
