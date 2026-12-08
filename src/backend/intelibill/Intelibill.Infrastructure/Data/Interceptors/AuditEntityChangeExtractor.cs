using System.Globalization;
using Intelibill.Application.Common.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Intelibill.Infrastructure.Data.Interceptors;

/// <summary>
/// Extracts original-versus-current property diffs for tracked entities classified under
/// <see cref="AuditEntityCaptureMode.GenericChangeCapture"/> in <see cref="AuditManifest"/>.
/// Always takes <c>ShopId</c> from the entity itself and skips no-op updates.
/// </summary>
internal static class AuditEntityChangeExtractor
{
    public static List<StagedAuditEvent> Extract(
        DbContext context,
        AuditManifest manifest,
        IReadOnlySet<AuditEntityRef> suppressedEntities)
    {
        var results = new List<StagedAuditEvent>();
        var entries = context.ChangeTracker.Entries().ToArray();

        foreach (var entry in entries)
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (!manifest.TryGetPolicy(entry.Metadata.ClrType, out var policy)
                || policy.CaptureMode != AuditEntityCaptureMode.GenericChangeCapture)
            {
                continue;
            }

            if (TryBuildEvent(entry, policy, suppressedEntities) is { } auditEvent)
            {
                results.Add(auditEvent);
            }
        }

        return results;
    }

    private static StagedAuditEvent? TryBuildEvent(
        EntityEntry entry,
        AuditEntityPolicy policy,
        IReadOnlySet<AuditEntityRef> suppressedEntities)
    {
        var shopId = ReadShopId(entry, policy);
        if (shopId == Guid.Empty)
        {
            return null;
        }

        var entityRef = new AuditEntityRef(policy.EntityTypeName, ReadEntityId(entry, policy));
        if (suppressedEntities.Contains(entityRef))
        {
            return null;
        }

        return entry.State switch
        {
            EntityState.Added => BuildCreatedEvent(entry, policy, shopId, entityRef),
            EntityState.Modified => BuildModifiedEvent(entry, policy, shopId, entityRef),
            EntityState.Deleted => BuildDeletedEvent(policy, shopId, entityRef),
            _ => null,
        };
    }

    private static StagedAuditEvent? BuildCreatedEvent(
        EntityEntry entry,
        AuditEntityPolicy policy,
        Guid shopId,
        AuditEntityRef entityRef)
    {
        if (string.IsNullOrWhiteSpace(policy.CreatedAction))
        {
            return null;
        }

        var changes = new List<AuditFieldChange>(policy.Fields.Count);
        foreach (var field in policy.Fields)
        {
            if (entry.Metadata.FindProperty(field.PropertyName) is null)
            {
                continue;
            }

            var current = entry.Property(field.PropertyName).CurrentValue;
            if (current is null)
            {
                continue;
            }

            changes.Add(field.IsPersonal
                ? new AuditFieldChange(field.EffectiveFieldName, null, null, ChangedOnly: true)
                : new AuditFieldChange(field.EffectiveFieldName, null, FormatValue(current)));
        }

        return new StagedAuditEvent(
            shopId,
            policy.CreatedAction,
            policy.Category,
            entityRef,
            Changes: changes.Count > 0 ? changes : null);
    }

    private static StagedAuditEvent? BuildModifiedEvent(
        EntityEntry entry,
        AuditEntityPolicy policy,
        Guid shopId,
        AuditEntityRef entityRef)
    {
        var changes = new List<AuditFieldChange>();
        foreach (var field in policy.Fields)
        {
            if (entry.Metadata.FindProperty(field.PropertyName) is null)
            {
                continue;
            }

            var prop = entry.Property(field.PropertyName);
            if (ValuesEqual(prop.OriginalValue, prop.CurrentValue))
            {
                continue;
            }

            changes.Add(field.IsPersonal
                ? new AuditFieldChange(field.EffectiveFieldName, null, null, ChangedOnly: true)
                : new AuditFieldChange(
                    field.EffectiveFieldName,
                    FormatValue(prop.OriginalValue),
                    FormatValue(prop.CurrentValue)));
        }

        if (changes.Count == 0)
        {
            return null;
        }

        var action = ResolveModifiedAction(entry, policy);
        if (string.IsNullOrWhiteSpace(action))
        {
            return null;
        }

        return new StagedAuditEvent(
            shopId,
            action,
            policy.Category,
            entityRef,
            Changes: changes);
    }

    private static StagedAuditEvent? BuildDeletedEvent(
        AuditEntityPolicy policy,
        Guid shopId,
        AuditEntityRef entityRef)
    {
        if (!policy.DeleteAsDeactivated || string.IsNullOrWhiteSpace(policy.DeactivatedAction))
        {
            return null;
        }

        return new StagedAuditEvent(
            shopId,
            policy.DeactivatedAction,
            policy.Category,
            entityRef);
    }

    private static string? ResolveModifiedAction(EntityEntry entry, AuditEntityPolicy policy)
    {
        if (!string.IsNullOrWhiteSpace(policy.DeactivatedAction)
            && !string.IsNullOrWhiteSpace(policy.DeactivationProperty)
            && entry.Metadata.FindProperty(policy.DeactivationProperty) is not null)
        {
            var prop = entry.Property(policy.DeactivationProperty);
            if (prop.OriginalValue is true && prop.CurrentValue is false)
            {
                return policy.DeactivatedAction;
            }
        }

        return policy.UpdatedAction;
    }

    private static Guid ReadShopId(EntityEntry entry, AuditEntityPolicy policy)
    {
        if (entry.Metadata.FindProperty(policy.ShopIdProperty) is null)
        {
            return Guid.Empty;
        }

        var prop = entry.Property(policy.ShopIdProperty);
        var raw = entry.State == EntityState.Deleted ? prop.OriginalValue : prop.CurrentValue;
        return raw is Guid id ? id : Guid.Empty;
    }

    private static string ReadEntityId(EntityEntry entry, AuditEntityPolicy policy)
    {
        var primary = ReadPropertyText(entry, policy.IdProperty);
        if (string.IsNullOrWhiteSpace(policy.SecondaryIdProperty))
        {
            return primary;
        }

        var secondary = ReadPropertyText(entry, policy.SecondaryIdProperty);
        return string.IsNullOrEmpty(secondary) ? primary : $"{primary}:{secondary}";
    }

    private static string ReadPropertyText(EntityEntry entry, string propertyName)
    {
        if (entry.Metadata.FindProperty(propertyName) is null)
        {
            return string.Empty;
        }

        var prop = entry.Property(propertyName);
        var raw = entry.State == EntityState.Deleted ? prop.OriginalValue : prop.CurrentValue;
        return FormatValue(raw) ?? string.Empty;
    }

    private static bool ValuesEqual(object? original, object? current)
    {
        if (ReferenceEquals(original, current))
        {
            return true;
        }

        if (original is null || current is null)
        {
            return false;
        }

        return (original, current) switch
        {
            (decimal a, decimal b) => a == b,
            (string a, string b) => string.Equals(a, b, StringComparison.Ordinal),
            (DateTimeOffset a, DateTimeOffset b) => a.UtcTicks == b.UtcTicks,
            _ => original.Equals(current),
        };
    }

    private static string? FormatValue(object? value) =>
        value switch
        {
            null => null,
            decimal d => AuditEventWriter.FormatDecimal(d),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            DateTime dt => dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            Guid g => g.ToString("D"),
            bool b => b ? "true" : "false",
            Enum e => e.ToString(),
            string s => s,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };
}
