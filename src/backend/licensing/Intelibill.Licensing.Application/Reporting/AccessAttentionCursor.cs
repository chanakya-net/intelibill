using System.Globalization;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Integrity-protected continuation bound to caller, session, live capability mask, normalized filters and a digest
/// fence over visible rows only (excluding the advancing clock). A hidden change or passage of time without crossing
/// a threshold keeps continuation valid; a grant change, crossed boundary or relevant receipt restarts it.
/// </summary>
public sealed record AccessAttentionCursor(
    int V,
    Guid Admin,
    Guid Session,
    int Capabilities,
    Guid? Account,
    string? Kind,
    Guid? ItemId,
    int? EndingWithinMinutes,
    int? AckAgeMinutes,
    string Fence,
    DateTimeOffset LastAt,
    string LastKind,
    string LastSubKind,
    Guid LastId,
    Guid LastShopId,
    Guid LastAffiliationId)
{
    public const string PurposeKind = "access-attention";
    private const int MaxLength = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AccessAttentionKey Last => new(
        LastAt,
        LastKind,
        LastSubKind,
        LastId,
        LastShopId,
        LastAffiliationId);

#pragma warning disable CA1062 // An explicit null guard on protector would change exception behavior.
    public string Encode(IReportingCursorProtector protector) =>
        protector.Protect(
            PurposeKind,
            Account ?? Guid.Empty,
            JsonSerializer.SerializeToUtf8Bytes(this, Json));
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on caller and protector and selection would change exception behavior.
    /// <summary>Null when absent; InvalidPage when tampered, malformed or minted for another caller or filter.</summary>
    public static ErrorOr<AccessAttentionCursor?> Decode(
        IReportingCursorProtector protector,
        string? value,
        AdminSessionCaller caller,
        AccessAttentionSelection selection)
    {
        if (value is null)
        {
            return (AccessAttentionCursor?)null;
        }

        AccessAttentionCursor? cursor = null;
        try
        {
            if (value.Length is > 0 and <= MaxLength
                && protector.Unprotect(PurposeKind, selection.Account ?? Guid.Empty, value) is { } payload)
            {
                cursor = JsonSerializer.Deserialize<AccessAttentionCursor>(payload, Json);
            }
        }
        catch (JsonException)
        {
            cursor = null;
        }

        var valid = cursor is { V: 1, Fence.Length: > 0, LastKind.Length: > 0, LastSubKind.Length: > 0 }
            && cursor.Admin == caller.AdminId
            && cursor.Session == caller.SessionId
            && cursor.Account == selection.Account
            && string.Equals(cursor.Kind, selection.Kind, StringComparison.Ordinal)
            && cursor.ItemId == selection.ItemId
            && cursor.EndingWithinMinutes == selection.EndingWithinMinutes
            && cursor.AckAgeMinutes == selection.AckAgeMinutes;
        return valid ? cursor : Errors.Reporting.InvalidPage;
    }
#pragma warning restore CA1062
}

/// <summary>Validated access-attention filters parsed strictly after live provider authorization.</summary>
public sealed record AccessAttentionSelection(
    Guid? Account,
    string? Kind,
    Guid? ItemId,
    int? EndingWithinMinutes,
    int? AckAgeMinutes,
    int Limit)
{
    public const int MaxWindowMinutes = 525_600;

#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public static ErrorOr<AccessAttentionSelection> Parse(AccessAttentionRequest request)
    {
        var account = ParseOptionalGuid(request.AccountId);
        if (account.IsError)
        {
            return account.Errors;
        }

        var kind = ParseOptionalKind(request.Kind);
        if (kind.IsError)
        {
            return kind.Errors;
        }

        var itemId = ParseOptionalGuid(request.ItemId);
        if (itemId.IsError || (itemId.Value is not null && kind.Value is null))
        {
            return Errors.Reporting.InvalidAccessAttentionFilter;
        }

        var endingWithin = ParseOptionalMinutes(request.EndingWithinMinutes);
        if (endingWithin.IsError)
        {
            return endingWithin.Errors;
        }

        var ackAge = ParseOptionalMinutes(request.AckAgeMinutes);
        if (ackAge.IsError)
        {
            return ackAge.Errors;
        }

        var limit = ReportingPartitions.DefaultPageSize;
        if (request.Limit is { } size
            && (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out limit)
                || limit is < 1 or > ReportingPartitions.MaxPageSize))
        {
            return Errors.Reporting.InvalidPage;
        }

        return new AccessAttentionSelection(
            account.Value,
            kind.Value,
            itemId.Value,
            endingWithin.Value,
            ackAge.Value,
            limit);
    }
#pragma warning restore CA1062

    private static ErrorOr<Guid?> ParseOptionalGuid(string? raw)
    {
        if (raw is null)
        {
            return (Guid?)null;
        }

        if (!Guid.TryParseExact(raw, "D", out var parsed) || parsed == Guid.Empty)
        {
            return Errors.Reporting.InvalidAccessAttentionFilter;
        }

        return parsed;
    }

    private static ErrorOr<string?> ParseOptionalKind(string? raw)
    {
        if (raw is null)
        {
            return (string?)null;
        }

        if (!AccessAttentionKinds.All.Contains(raw, StringComparer.Ordinal))
        {
            return Errors.Reporting.InvalidAccessAttentionFilter;
        }

        return raw;
    }

    private static ErrorOr<int?> ParseOptionalMinutes(string? raw)
    {
        if (raw is null)
        {
            return (int?)null;
        }

        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            || minutes is < 0 or > MaxWindowMinutes)
        {
            return Errors.Reporting.InvalidAccessAttentionFilter;
        }

        return minutes;
    }
}
