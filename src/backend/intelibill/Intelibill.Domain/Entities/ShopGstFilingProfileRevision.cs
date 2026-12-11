using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

/// <summary>Append-only declaration of a regular GST shop's filing frequency and turnover band.</summary>
public sealed class ShopGstFilingProfileRevision : BaseEntity
{
    public const int MaxReasonLength = 500;

    public Guid ShopId { get; private set; }
    public int Revision { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public GstFilingFrequency FilingFrequency { get; private set; }
    public AggregateTurnoverBand TurnoverBand { get; private set; }
    public Guid DeclaredByUserId { get; private set; }
    public DateTimeOffset DeclaredAt { get; private set; }
    public string Reason { get; private set; } = string.Empty;

    private ShopGstFilingProfileRevision() { }

    internal static ShopGstFilingProfileRevision Record(
        Guid shopId,
        int revision,
        DateOnly effectiveFrom,
        GstFilingFrequency filingFrequency,
        AggregateTurnoverBand turnoverBand,
        (Guid DeclaredByUserId, DateTimeOffset DeclaredAt, string Reason) declaration)
    {
        var (declaredByUserId, declaredAt, reason) = declaration;
        var entity = new ShopGstFilingProfileRevision
        {
            ShopId = shopId,
            Revision = revision,
            EffectiveFrom = effectiveFrom,
            FilingFrequency = filingFrequency,
            TurnoverBand = turnoverBand,
            DeclaredByUserId = declaredByUserId,
            DeclaredAt = declaredAt,
            CreatedAt = declaredAt,
            Reason = reason,
        };

        entity.AddDomainEvent(new ShopGstFilingProfileRevisedDomainEvent(
            shopId,
            entity.Id,
            revision,
            effectiveFrom,
            filingFrequency,
            turnoverBand));

        return entity;
    }
}
