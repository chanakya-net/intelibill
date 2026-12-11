using System.Globalization;
using System.Text;

namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Builds bounded, redacted version-1 NDJSON audit events. Never throws into a business save.
/// </summary>
public sealed class AuditEventWriter(
    IAuditFieldDropReporter? fieldDropReporter = null,
    IAuditFieldClassifier? fieldClassifier = null)
{
    public const int CurrentVersion = 1;
    public const int MaxStringBytes = 256;
    public const int MaxChanges = 32;
    public const int MaxEventBytes = 16_384;

    public static string FormatDecimal(decimal value) =>
        value.ToString(CultureInfo.InvariantCulture);

    public SerializedAuditEvent Write(
        StagedAuditEvent staged,
        IAuditContext context,
        DateTimeOffset occurredAt)
    {
        var utcOccurredAt = occurredAt.ToUniversalTime();
        var eventId = Guid.CreateVersion7(utcOccurredAt);
        var shopId = staged?.ShopId ?? Guid.Empty;

        try
        {
            return BuildCore(staged, context, eventId, shopId, utcOccurredAt);
        }
#pragma warning disable CA1031 // Keep the existing audit failure policy for unexpected exceptions.
        catch (Exception)
#pragma warning restore CA1031
        {
            var fallback = SerializeMinimalFallback(eventId, shopId, null, utcOccurredAt, staged?.Action);
            return new SerializedAuditEvent(eventId, shopId, utcOccurredAt, fallback, 0);
        }
    }

    public SerializedIdentityAuditEvent WriteIdentity(
        StagedIdentityAuditEvent staged,
        IAuditContext context,
        DateTimeOffset occurredAt)
    {
        var utcOccurredAt = occurredAt.ToUniversalTime();
        var eventId = Guid.CreateVersion7(utcOccurredAt);
        var userId = staged?.UserId ?? Guid.Empty;

        try
        {
            return BuildIdentityCore(staged, context, eventId, userId, utcOccurredAt);
        }
#pragma warning disable CA1031 // Keep the existing audit failure policy for unexpected exceptions.
        catch (Exception)
#pragma warning restore CA1031
        {
            var fallback = SerializeMinimalFallback(eventId, null, userId, utcOccurredAt, staged?.Action);
            return new SerializedIdentityAuditEvent(eventId, userId, utcOccurredAt, fallback, 0);
        }
    }

    public static string TruncateUtf8(string value, int maxBytes = MaxStringBytes)
    {
        if (string.IsNullOrEmpty(value) || maxBytes <= 0)
        {
            return string.Empty;
        }

        if (Encoding.UTF8.GetByteCount(value) <= maxBytes)
        {
            return value;
        }

        var byteCount = 0;
        var charCount = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var nextBytes = rune.Utf8SequenceLength;
            if (byteCount + nextBytes > maxBytes)
            {
                break;
            }

            byteCount += nextBytes;
            charCount += rune.Utf16SequenceLength;
        }

        return value[..charCount];
    }

    private SerializedAuditEvent BuildCore(
        StagedAuditEvent? staged,
        IAuditContext? context,
        Guid eventId,
        Guid shopId,
        DateTimeOffset occurredAt)
    {
        var droppedFields = 0;
        var truncated = false;

        var actor = ResolveSafeActor(staged?.ActorOverride, context);
        var action = TruncateUtf8(string.IsNullOrWhiteSpace(staged?.Action) ? "Unknown.Action" : staged.Action.Trim());
        var category = staged?.Category ?? AuditCategory.Fact;
        var entity = ResolveSafeEntity(staged?.Entity);
        var traceId = string.IsNullOrWhiteSpace(context?.TraceId) ? null : TruncateUtf8(context.TraceId.Trim());

        var changes = SanitizeChanges(staged?.Changes, ref droppedFields, ref truncated);
        var summary = SanitizeMetadata(staged?.Summary, ref droppedFields);
        var eventContext = SanitizeMetadata(staged?.Context, ref droppedFields);

        var envelope = new AuditPayloadEnvelope(
            eventId,
            shopId,
            null,
            occurredAt,
            actor,
            action,
            category,
            entity,
            traceId,
            changes,
            summary,
            eventContext,
            truncated);
        var json = SerializeWithBounds(envelope);

        if (droppedFields > 0)
        {
            fieldDropReporter?.RecordFieldsDropped(droppedFields);
        }

        return new SerializedAuditEvent(eventId, shopId, occurredAt, json, droppedFields);
    }

    private SerializedIdentityAuditEvent BuildIdentityCore(
        StagedIdentityAuditEvent? staged,
        IAuditContext? context,
        Guid eventId,
        Guid userId,
        DateTimeOffset occurredAt)
    {
        var droppedFields = 0;

        var actor = ResolveSafeActor(staged?.ActorOverride, context);
        var action = TruncateUtf8(string.IsNullOrWhiteSpace(staged?.Action) ? "Unknown.Action" : staged.Action.Trim());
        var category = staged?.Category ?? AuditCategory.Access;
        var entity = ResolveSafeEntity(staged?.Entity);
        var traceId = string.IsNullOrWhiteSpace(context?.TraceId) ? null : TruncateUtf8(context.TraceId.Trim());

        var summary = SanitizeMetadata(staged?.Summary, ref droppedFields);
        var eventContext = SanitizeMetadata(staged?.Context, ref droppedFields);

        var envelope = new AuditPayloadEnvelope(
            eventId,
            null,
            userId,
            occurredAt,
            actor,
            action,
            category,
            entity,
            traceId,
            null,
            summary,
            eventContext,
            Truncated: false);
        var json = SerializeWithBounds(envelope);

        if (droppedFields > 0)
        {
            fieldDropReporter?.RecordFieldsDropped(droppedFields);
        }

        return new SerializedIdentityAuditEvent(eventId, userId, occurredAt, json, droppedFields);
    }

    private bool IsCredentialName(string? name) =>
        fieldClassifier?.IsCredentialName(name) ?? AuditFieldRedaction.IsCredentialName(name);

    private bool IsPersonalFieldName(string? name) =>
        fieldClassifier?.IsPersonalFieldName(name) ?? AuditFieldRedaction.IsPersonalFieldName(name);

    private static AuditActor ResolveSafeActor(AuditActor? actorOverride, IAuditContext? context)
    {
        var resolved = context is not null
            ? context.ResolveActor(actorOverride)
            : actorOverride ?? new AuditActor(AuditActorKind.System, null, null, null);

        return new AuditActor(
            resolved.Kind,
            resolved.UserId,
            string.IsNullOrWhiteSpace(resolved.Role) ? null : TruncateUtf8(resolved.Role.Trim()),
            string.IsNullOrWhiteSpace(resolved.DeviceId) ? null : TruncateUtf8(resolved.DeviceId.Trim()));
    }

    private static AuditEntityRef ResolveSafeEntity(AuditEntityRef? entity)
    {
        var type = string.IsNullOrWhiteSpace(entity?.Type) ? "Unknown" : TruncateUtf8(entity.Type.Trim());
        var id = string.IsNullOrWhiteSpace(entity?.Id) ? string.Empty : TruncateUtf8(entity.Id.Trim());
        return new AuditEntityRef(type, id);
    }

    private List<SanitizedAuditChange>? SanitizeChanges(
        IReadOnlyList<AuditFieldChange>? changes,
        ref int droppedFields,
        ref bool truncated)
    {
        if (changes is null || changes.Count == 0)
        {
            return null;
        }

        var result = new List<SanitizedAuditChange>(Math.Min(changes.Count, MaxChanges));
        foreach (var change in changes)
        {
            if (string.IsNullOrWhiteSpace(change.Field) || IsCredentialName(change.Field))
            {
                droppedFields++;
                continue;
            }

            if (result.Count >= MaxChanges)
            {
                truncated = true;
                break;
            }

            var fieldName = TruncateUtf8(change.Field.Trim());
            var changedOnly = change.ChangedOnly || IsPersonalFieldName(fieldName);
            result.Add(changedOnly
                ? new SanitizedAuditChange(fieldName, null, null, ChangedOnly: true)
                : new SanitizedAuditChange(
                    fieldName,
                    change.From is null ? null : TruncateUtf8(change.From),
                    change.To is null ? null : TruncateUtf8(change.To),
                    ChangedOnly: false));
        }

        return result.Count == 0 ? null : result;
    }

    private List<KeyValuePair<string, string>>? SanitizeMetadata(
        IReadOnlyDictionary<string, string?>? values,
        ref int droppedFields)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        var result = new List<KeyValuePair<string, string>>(values.Count);
        foreach (var (key, value) in values)
        {
            if (string.IsNullOrWhiteSpace(key)
                || IsCredentialName(key)
                || IsPersonalFieldName(key))
            {
                droppedFields++;
                continue;
            }

            if (value is null)
            {
                continue;
            }

            result.Add(new KeyValuePair<string, string>(
                TruncateUtf8(key.Trim()),
                TruncateUtf8(value)));
        }

        return result.Count == 0 ? null : result;
    }

    private static string SerializeWithBounds(AuditPayloadEnvelope envelope)
    {
        var current = envelope;
        var bytes = AuditEventJsonSerializer.SerializePayloadBytes(in current);

        if (bytes.Length > MaxEventBytes && current.Changes is not null)
        {
            current = current with { Changes = null, Truncated = true };
            bytes = AuditEventJsonSerializer.SerializePayloadBytes(in current);
        }

        if (bytes.Length > MaxEventBytes && current.Summary is not null)
        {
            current = current with { Summary = null, Truncated = true };
            bytes = AuditEventJsonSerializer.SerializePayloadBytes(in current);
        }

        if (bytes.Length > MaxEventBytes && current.Context is not null)
        {
            current = current with { Context = null, Truncated = true };
            bytes = AuditEventJsonSerializer.SerializePayloadBytes(in current);
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static string SerializeMinimalFallback(
        Guid eventId,
        Guid? shopId,
        Guid? userId,
        DateTimeOffset occurredAt,
        string? action)
    {
        var safeAction = string.IsNullOrWhiteSpace(action) ? "Unknown.Action" : TruncateUtf8(action.Trim());
        var envelope = new AuditPayloadEnvelope(
            eventId,
            shopId,
            userId,
            occurredAt,
            new AuditActor(AuditActorKind.System, null, null, null),
            safeAction,
            AuditCategory.Fact,
            new AuditEntityRef("Unknown", string.Empty),
            null,
            null,
            null,
            null,
            Truncated: true);
        var bytes = AuditEventJsonSerializer.SerializePayloadBytes(in envelope);
        return Encoding.UTF8.GetString(bytes);
    }
}
