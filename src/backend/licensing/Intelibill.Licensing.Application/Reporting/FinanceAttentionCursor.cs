using System.Globalization;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Integrity-protected continuation bound to the caller, session, filters, invoice-issuance policy and a fence over
/// the selected unresolved facts. The advancing clock is deliberately excluded so unchanged pages stay resumable while
/// any due-state or membership change restarts continuation.
/// </summary>
public sealed record FinanceAttentionCursor(
    int V,
    Guid Admin,
    Guid Session,
    Guid? Account,
    string? Kind,
    string PolicyStatus,
    string? TargetDuration,
    string Fence,
    DateTimeOffset LastAt,
    string LastKind,
    Guid LastId)
{
    public const string PurposeKind = "finance-attention";
    private const int MaxLength = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public FinanceAttentionKey Last => new(LastAt, LastKind, LastId);

#pragma warning disable CA1062 // An explicit null guard on protector would change exception behavior.
    public string Encode(IReportingCursorProtector protector) =>
        protector.Protect(
            PurposeKind,
            Account ?? Guid.Empty,
            JsonSerializer.SerializeToUtf8Bytes(this, Json));
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on policy would change exception behavior.
    public bool MatchesPolicy(InvoiceIssuanceTargetSnapshot policy) =>
        string.Equals(PolicyStatus, policy.Status, StringComparison.Ordinal)
        && string.Equals(TargetDuration, policy.TargetDuration, StringComparison.Ordinal);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on caller and protector and selection would change exception behavior.
    /// <summary>Null when absent; an error when tampered, malformed or minted for another caller or filter.</summary>
    public static ErrorOr<FinanceAttentionCursor?> Decode(
        IReportingCursorProtector protector,
        string? value,
        AdminSessionCaller caller,
        FinanceAttentionSelection selection)
    {
        if (value is null)
        {
            return (FinanceAttentionCursor?)null;
        }

        FinanceAttentionCursor? cursor = null;
        try
        {
            if (value.Length is > 0 and <= MaxLength
                && protector.Unprotect(PurposeKind, selection.Account ?? Guid.Empty, value) is { } payload)
            {
                cursor = JsonSerializer.Deserialize<FinanceAttentionCursor>(payload, Json);
            }
        }
        catch (JsonException)
        {
            cursor = null;
        }

        var valid = cursor is { V: 1, Fence.Length: > 0, LastKind.Length: > 0, PolicyStatus.Length: > 0 }
            && cursor.Admin == caller.AdminId
            && cursor.Session == caller.SessionId
            && cursor.Account == selection.Account
            && string.Equals(cursor.Kind, selection.Kind, StringComparison.Ordinal);
        return valid ? cursor : Errors.Reporting.InvalidPage;
    }
#pragma warning restore CA1062
}

/// <summary>Validated account, category and page-size filter parsed strictly after live Billing authorization.</summary>
public sealed record FinanceAttentionSelection(
    Guid? Account,
    string? Kind,
    int Limit)
{
#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public static ErrorOr<FinanceAttentionSelection> Parse(FinanceAttentionRequest request)
    {
        Guid? account = null;
        if (request.AccountId is { } text)
        {
            if (!Guid.TryParseExact(text, "D", out var parsed) || parsed == Guid.Empty)
            {
                return Errors.Reporting.InvalidAttentionFilter;
            }

            account = parsed;
        }

        string? kind = null;
        if (request.Kind is { } rawKind)
        {
            if (!FinanceAttentionKinds.All.Contains(rawKind, StringComparer.Ordinal))
            {
                return Errors.Reporting.InvalidAttentionFilter;
            }

            kind = rawKind;
        }

        var limit = ReportingPartitions.DefaultPageSize;
        if (request.Limit is { } size
            && (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out limit)
                || limit is < 1 or > ReportingPartitions.MaxPageSize))
        {
            return Errors.Reporting.InvalidPage;
        }

        return new FinanceAttentionSelection(account, kind, limit);
    }
#pragma warning restore CA1062
}
