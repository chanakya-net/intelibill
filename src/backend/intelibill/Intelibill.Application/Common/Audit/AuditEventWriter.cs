using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Builds bounded, redacted version-1 NDJSON audit events. Never throws into a business save.
/// </summary>
public sealed class AuditEventWriter(IAuditFieldDropReporter? fieldDropReporter = null)
{
    public const int CurrentVersion = 1;
    public const int MaxStringBytes = 256;
    public const int MaxChanges = 32;
    public const int MaxEventBytes = 16_384;

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        SkipValidation = false,
    };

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
        catch (Exception)
        {
            var fallback = SerializeMinimalFallback(eventId, shopId, utcOccurredAt, staged?.Action);
            return new SerializedAuditEvent(eventId, shopId, utcOccurredAt, fallback, 0);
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

        var json = SerializeWithBounds(
            eventId,
            shopId,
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

        if (droppedFields > 0)
        {
            fieldDropReporter?.RecordFieldsDropped(droppedFields);
        }

        return new SerializedAuditEvent(eventId, shopId, occurredAt, json, droppedFields);
    }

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

    private static List<SanitizedChange>? SanitizeChanges(
        IReadOnlyList<AuditFieldChange>? changes,
        ref int droppedFields,
        ref bool truncated)
    {
        if (changes is null || changes.Count == 0)
        {
            return null;
        }

        var result = new List<SanitizedChange>(Math.Min(changes.Count, MaxChanges));
        foreach (var change in changes)
        {
            if (string.IsNullOrWhiteSpace(change.Field) || AuditFieldRedaction.IsCredentialName(change.Field))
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
            var changedOnly = change.ChangedOnly || AuditFieldRedaction.IsPersonalFieldName(fieldName);
            result.Add(changedOnly
                ? new SanitizedChange(fieldName, null, null, ChangedOnly: true)
                : new SanitizedChange(
                    fieldName,
                    change.From is null ? null : TruncateUtf8(change.From),
                    change.To is null ? null : TruncateUtf8(change.To),
                    ChangedOnly: false));
        }

        return result.Count == 0 ? null : result;
    }

    private static List<KeyValuePair<string, string>>? SanitizeMetadata(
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
                || AuditFieldRedaction.IsCredentialName(key)
                || AuditFieldRedaction.IsPersonalFieldName(key))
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

    private static string SerializeWithBounds(
        Guid eventId,
        Guid shopId,
        DateTimeOffset occurredAt,
        AuditActor actor,
        string action,
        AuditCategory category,
        AuditEntityRef entity,
        string? traceId,
        List<SanitizedChange>? changes,
        List<KeyValuePair<string, string>>? summary,
        List<KeyValuePair<string, string>>? eventContext,
        bool truncated)
    {
        var currentChanges = changes;
        var currentSummary = summary;
        var currentContext = eventContext;
        var isTruncated = truncated;

        var bytes = SerializePayloadBytes(
            eventId, shopId, occurredAt, actor, action, category, entity, traceId,
            currentChanges, currentSummary, currentContext, isTruncated);

        if (bytes.Length > MaxEventBytes && currentChanges is not null)
        {
            currentChanges = null;
            isTruncated = true;
            bytes = SerializePayloadBytes(
                eventId, shopId, occurredAt, actor, action, category, entity, traceId,
                currentChanges, currentSummary, currentContext, isTruncated);
        }

        if (bytes.Length > MaxEventBytes && currentSummary is not null)
        {
            currentSummary = null;
            isTruncated = true;
            bytes = SerializePayloadBytes(
                eventId, shopId, occurredAt, actor, action, category, entity, traceId,
                currentChanges, currentSummary, currentContext, isTruncated);
        }

        if (bytes.Length > MaxEventBytes && currentContext is not null)
        {
            currentContext = null;
            isTruncated = true;
            bytes = SerializePayloadBytes(
                eventId, shopId, occurredAt, actor, action, category, entity, traceId,
                currentChanges, currentSummary, currentContext, isTruncated);
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static byte[] SerializePayloadBytes(
        Guid eventId,
        Guid shopId,
        DateTimeOffset occurredAt,
        AuditActor actor,
        string action,
        AuditCategory category,
        AuditEntityRef entity,
        string? traceId,
        List<SanitizedChange>? changes,
        List<KeyValuePair<string, string>>? summary,
        List<KeyValuePair<string, string>>? eventContext,
        bool truncated)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using var writer = new Utf8JsonWriter(buffer, WriterOptions);

        writer.WriteStartObject();
        writer.WriteNumber("v", CurrentVersion);
        writer.WriteString("id", eventId.ToString("D"));
        writer.WriteString("shopId", shopId.ToString("D"));
        writer.WriteString("occurredAt", occurredAt.ToString("O", CultureInfo.InvariantCulture));

        WriteActor(writer, actor);

        writer.WriteString("action", action);
        writer.WriteString("category", category.ToString());

        writer.WriteStartObject("entity");
        writer.WriteString("type", entity.Type);
        writer.WriteString("id", entity.Id);
        writer.WriteEndObject();

        if (traceId is null)
        {
            writer.WriteNull("traceId");
        }
        else
        {
            writer.WriteString("traceId", traceId);
        }

        WriteChanges(writer, changes);
        WriteMap(writer, "summary", summary);
        WriteMap(writer, "context", eventContext);

        if (truncated)
        {
            writer.WriteBoolean("truncated", true);
        }

        writer.WriteEndObject();
        writer.Flush();

        return buffer.WrittenSpan.ToArray();
    }

    private static void WriteActor(Utf8JsonWriter writer, AuditActor actor)
    {
        writer.WriteStartObject("actor");
        writer.WriteString("kind", actor.Kind.ToString());

        if (actor.UserId.HasValue)
        {
            writer.WriteString("userId", actor.UserId.Value.ToString("D"));
        }
        else
        {
            writer.WriteNull("userId");
        }

        if (actor.Role is not null)
        {
            writer.WriteString("role", actor.Role);
        }
        else
        {
            writer.WriteNull("role");
        }

        if (actor.DeviceId is not null)
        {
            writer.WriteString("deviceId", actor.DeviceId);
        }
        else
        {
            writer.WriteNull("deviceId");
        }

        writer.WriteEndObject();
    }

    private static void WriteChanges(Utf8JsonWriter writer, List<SanitizedChange>? changes)
    {
        if (changes is null || changes.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("changes");
        foreach (var change in changes)
        {
            writer.WriteStartObject();
            writer.WriteString("field", change.Field);
            if (change.ChangedOnly)
            {
                writer.WriteBoolean("changed", true);
            }
            else
            {
                WriteNullableString(writer, "from", change.From);
                WriteNullableString(writer, "to", change.To);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteMap(Utf8JsonWriter writer, string propertyName, List<KeyValuePair<string, string>>? entries)
    {
        if (entries is null || entries.Count == 0)
        {
            return;
        }

        writer.WriteStartObject(propertyName);
        foreach (var (key, value) in entries)
        {
            writer.WriteString(key, value);
        }

        writer.WriteEndObject();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    private static string SerializeMinimalFallback(
        Guid eventId,
        Guid shopId,
        DateTimeOffset occurredAt,
        string? action)
    {
        var safeAction = string.IsNullOrWhiteSpace(action) ? "Unknown.Action" : TruncateUtf8(action.Trim());
        var bytes = SerializePayloadBytes(
            eventId,
            shopId,
            occurredAt,
            new AuditActor(AuditActorKind.System, null, null, null),
            safeAction,
            AuditCategory.Fact,
            new AuditEntityRef("Unknown", string.Empty),
            null,
            null,
            null,
            null,
            truncated: true);
        return Encoding.UTF8.GetString(bytes);
    }

    private readonly record struct SanitizedChange(
        string Field,
        string? From,
        string? To,
        bool ChangedOnly);
}
