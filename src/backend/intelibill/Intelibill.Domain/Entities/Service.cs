using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

public sealed class Service : BaseEntity
{
    public Guid ShopId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public decimal Price { get; private set; }
    public string? HsnCode { get; private set; }
    public decimal TaxRatePercent { get; private set; }
    public bool TaxIncluded { get; private set; }
    public GstSupplyClass SupplyClass { get; private set; } = GstSupplyClass.Taxable;
    public int? SalesGstApprovedRevision { get; private set; }
    public DateTimeOffset? SalesGstApprovedAt { get; private set; }
    public Guid? SalesGstApprovedByUserId { get; private set; }
    public bool IsActive { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public uint Version { get; private set; }

    private Service() { }

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on code and name would change exception behavior.
    public static Service Create(
        Guid shopId,
        string code,
        string name,
        string? description,
        decimal price,
        string? hsnCode,
        decimal taxRatePercent,
        bool taxIncluded,
        bool isActive,
        Guid createdBy,
        GstSupplyClass supplyClass = GstSupplyClass.Taxable)
    {
        return new Service
        {
            ShopId = shopId,
            Code = code.Trim(),
            Name = name.Trim(),
            Description = NormalizeOptional(description),
            Price = price,
            HsnCode = NormalizeOptional(hsnCode),
            TaxRatePercent = taxRatePercent,
            TaxIncluded = taxIncluded,
            SupplyClass = supplyClass,
            IsActive = isActive,
            CreatedBy = createdBy,
        };
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on name would change exception behavior.
    public void Update(
        string name,
        string? description,
        decimal price,
        string? hsnCode,
        decimal taxRatePercent,
        bool taxIncluded,
        Guid updatedBy,
        GstSupplyClass supplyClass = GstSupplyClass.Taxable)
    {
        Name = name.Trim();
        Description = NormalizeOptional(description);
        Price = price;
        HsnCode = NormalizeOptional(hsnCode);
        TaxRatePercent = taxRatePercent;
        TaxIncluded = taxIncluded;
        SupplyClass = supplyClass;
        UpdatedBy = updatedBy;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004

    public void Activate(Guid updatedBy)
    {
        if (IsActive)
        {
            return;
        }

        IsActive = true;
        UpdatedBy = updatedBy;
    }

    public void Deactivate(Guid updatedBy)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        UpdatedBy = updatedBy;
    }

    public void ApproveSalesGst(int conversionRevision, Guid actorUserId, DateTimeOffset approvedAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(conversionRevision);
        SalesGstApprovedRevision = conversionRevision;
        SalesGstApprovedAt = approvedAt;
        SalesGstApprovedByUserId = actorUserId;
        UpdatedBy = actorUserId;
    }

    public void ClearSalesGstApproval()
    {
        SalesGstApprovedRevision = null;
        SalesGstApprovedAt = null;
        SalesGstApprovedByUserId = null;
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
