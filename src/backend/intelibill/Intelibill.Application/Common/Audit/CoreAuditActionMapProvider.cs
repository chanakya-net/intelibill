using System.Globalization;
using Intelibill.Domain.Events;

namespace Intelibill.Application.Common.Audit;

public sealed class CoreAuditActionMapProvider : IAuditDomainEventMapProvider
{
    public void Configure(AuditActionMapBuilder builder)
    {
        builder.Map<ItemCreatedDomainEvent>(e =>
        {
            var entity = new AuditEntityRef("Item", e.ItemId.ToString("D"));
            var summary = new Dictionary<string, string?>
            {
                ["barcode"] = e.Barcode,
                ["itemName"] = e.Name,
            };

            return new AuditMappedEvent(
                new StagedAuditEvent(
                    e.ShopId,
                    AuditActions.ItemCreated,
                    AuditCategory.Change,
                    entity,
                    Summary: summary),
                SuppressGenericCaptureFor: entity);
        });

        builder.Map<ShopGstFilingProfileRevisedDomainEvent>(e =>
        {
            var entity = new AuditEntityRef("GstFilingProfile", e.RevisionId.ToString("D"));
            var summary = new Dictionary<string, string?>
            {
                ["revision"] = e.Revision.ToString(CultureInfo.InvariantCulture),
                ["effectiveFrom"] = e.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["filingFrequency"] = e.FilingFrequency.ToString(),
                ["turnoverBand"] = e.TurnoverBand.ToString(),
            };

            return new AuditMappedEvent(
                new StagedAuditEvent(
                    e.ShopId,
                    AuditActions.GstFilingProfileRevised,
                    AuditCategory.Settings,
                    entity,
                    Summary: summary));
        });

        builder.Map<ShopPurchaseBasisChangedDomainEvent>(e =>
        {
            var entity = new AuditEntityRef("Shop", e.ShopId.ToString("D"));
            var summary = new Dictionary<string, string?>
            {
                ["basisKind"] = e.BasisKind,
                ["basisValue"] = e.BasisValue,
                ["effectiveFrom"] = e.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            };

            return new AuditMappedEvent(
                new StagedAuditEvent(
                    e.ShopId,
                    AuditActions.PurchaseBasisChanged,
                    AuditCategory.Settings,
                    entity,
                    Summary: summary),
                SuppressGenericCaptureFor: entity);
        });

        builder.Ignore<PasswordResetRequestedEvent>(
            "Account-scoped credential reset event; deferred to slice 5 identity outbox and never carries ResetLink.");
        builder.Ignore<UserRegisteredEvent>(
            "Account-scoped identity registration event; deferred to slice 5 identity outbox.");
        builder.Ignore<DiscountRuleChangedDomainEvent>(
            "Cache invalidation signal; DiscountRule changes are captured via generic change capture.");
        builder.Ignore<ItemApplicabilityChangedDomainEvent>(
            "Cache invalidation signal; Item updates are captured via generic change capture.");
        builder.Ignore<InventoryStockChangedDomainEvent>(
            "Stock cache invalidation signal; stock movements are audited through posted fact events.");
    }
}
