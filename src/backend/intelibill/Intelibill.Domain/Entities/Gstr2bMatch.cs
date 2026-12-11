using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Entities;

public sealed class Gstr2bMatch : BaseEntity
{
    private Gstr2bMatch() { }

    public Guid ShopId { get; private set; }
    public Guid ImportId { get; private set; }
    public string RecipientGstin { get; private set; } = string.Empty;
    public int ReturnPeriodValue { get; private set; }
    public GstReturnMonth ReturnPeriod => new(ReturnPeriodValue);
    public string MatchKey { get; private set; } = string.Empty;
    public Gstr2bMatchOutcome Outcome { get; private set; }
    public Guid? Gstr2bLineId { get; private set; }
    public Guid? SupplierBillId { get; private set; }
    public Gstr2bDifference Differences { get; private set; }
    public decimal TaxableDifference { get; private set; }
    public decimal IgstDifference { get; private set; }
    public decimal CgstDifference { get; private set; }
    public decimal SgstDifference { get; private set; }
    public decimal CessDifference { get; private set; }
    public bool IsUserConfirmed { get; private set; }
    public Gstr2bAmounts Deltas => new(TaxableDifference, IgstDifference, CgstDifference, SgstDifference, CessDifference);

#pragma warning disable CA1062 // An explicit null guard on import would change exception behavior.
    public static Gstr2bMatch Create(
        Gstr2bImport import,
        string matchKey,
        Gstr2bMatchOutcome outcome,
        (Guid? Gstr2bLineId, Guid? SupplierBillId) pair,
        (Gstr2bDifference Differences, Gstr2bAmounts Deltas) comparison,
        bool isUserConfirmed)
    {
        var (gstr2bLineId, supplierBillId) = pair;
        var (differences, deltas) = comparison;
        return new()
        {
            ShopId = import.ShopId,
            ImportId = import.Id,
            RecipientGstin = import.RecipientGstin,
            ReturnPeriodValue = import.ReturnPeriod.Value,
            MatchKey = matchKey,
            Outcome = outcome,
            Gstr2bLineId = gstr2bLineId,
            SupplierBillId = supplierBillId,
            Differences = differences,
            TaxableDifference = deltas.TaxableValue,
            IgstDifference = deltas.Igst,
            CgstDifference = deltas.Cgst,
            SgstDifference = deltas.Sgst,
            CessDifference = deltas.Cess,
            IsUserConfirmed = isUserConfirmed,
            CreatedAt = import.ImportedAt,
        };
    }
#pragma warning restore CA1062
}
