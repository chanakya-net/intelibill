using Intelibill.Domain.Common;
using Intelibill.Domain.Events;

namespace Intelibill.Domain.Entities;

public sealed class BatchExpiryRevision : BaseEntity
{
    public Guid ShopId { get; private set; }
    public Guid ItemId { get; private set; }
    public Guid InventoryBatchId { get; private set; }
    public DateOnly? PreviousExpiryDate { get; private set; }
    public DateOnly? NewExpiryDate { get; private set; }
    public DateOnly? PreviousManufacturingDate { get; private set; }
    public DateOnly? NewManufacturingDate { get; private set; }
    public uint PreviousBatchVersion { get; private set; }
    public long CatalogVersion { get; private set; }
    public Guid ActorUserId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public DateTimeOffset EffectiveAt { get; private set; }
    private BatchExpiryRevision() { }
#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
#pragma warning disable CA1062 // An explicit null guard on batch and reason would change exception behavior.
    public static BatchExpiryRevision Create(
        InventoryBatch batch,
        DateOnly? expiry,
        DateOnly? manufacturing,
        Guid actor,
        string reason,
        DateTimeOffset at,
        long catalogVersion)
    {
        var trimmedReason = reason.Trim();
        var revision = new BatchExpiryRevision
        {
            ShopId = batch.ShopId,
            ItemId = batch.ItemId,
            InventoryBatchId = batch.Id,
            PreviousExpiryDate = batch.ExpiryDate,
            PreviousManufacturingDate = batch.ManufacturingDate,
            NewExpiryDate = expiry,
            NewManufacturingDate = manufacturing,
            PreviousBatchVersion = batch.Version,
            CatalogVersion = catalogVersion,
            ActorUserId = actor,
            Reason = trimmedReason,
            EffectiveAt = at,
        };
        revision.AddDomainEvent(new BatchExpiryRevisedDomainEvent(
            revision.ShopId,
            revision.ItemId,
            revision.InventoryBatchId,
            batch.BatchNumber,
            revision.PreviousExpiryDate,
            revision.NewExpiryDate,
            revision.PreviousManufacturingDate,
            revision.NewManufacturingDate,
            trimmedReason));
        return revision;
    }
#pragma warning restore CA1062
#pragma warning restore IB1004
}
