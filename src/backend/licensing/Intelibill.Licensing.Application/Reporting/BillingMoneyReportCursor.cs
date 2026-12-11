using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Integrity-protected continuation bound to the provider, session, normalised selection, frozen cutoff and
/// evidence fence. It carries no authority: the live grant is re-read on every page.
/// </summary>
public sealed record BillingMoneyReportCursor(int V, Guid Admin, Guid Session, Guid? Account, string Currency,
    DateTimeOffset From, DateTimeOffset To, DateTimeOffset Cutoff, string Fence, DateTimeOffset LastAt, string LastKind,
    Guid LastId)
{
    public const string Kind = "money";
    private const int MaxLength = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public MoneyFactKey Last => new(LastAt, LastKind, LastId);

#pragma warning disable CA1062 // An explicit null guard on protector would change exception behavior.
    public string Encode(IReportingCursorProtector protector) =>
        protector.Protect(Kind, Account ?? Guid.Empty, JsonSerializer.SerializeToUtf8Bytes(this, Json));
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on caller and protector and selection would change exception behavior.
    /// <summary>Null when absent; an error when tampered, malformed or minted for another caller or selection.</summary>
    public static ErrorOr<BillingMoneyReportCursor?> Decode(IReportingCursorProtector protector, string? value,
        AdminSessionCaller caller, MoneyReportSelection selection)
    {
        if (value is null)
        {
            return (BillingMoneyReportCursor?)null;
        }

        BillingMoneyReportCursor? cursor = null;
        try
        {
            if (value.Length is > 0 and <= MaxLength
                && protector.Unprotect(Kind, selection.Account ?? Guid.Empty, value) is { } payload)
            {
                cursor = JsonSerializer.Deserialize<BillingMoneyReportCursor>(payload, Json);
            }
        }
        catch (JsonException)
        {
            cursor = null;
        }
        return cursor is { V: 1, Fence.Length: > 0, LastKind.Length: > 0 } && cursor.Admin == caller.AdminId
            && cursor.Session == caller.SessionId && cursor.Account == selection.Account
            && cursor.Currency == selection.Currency && cursor.From == selection.From && cursor.To == selection.To
                ? cursor : Errors.Reporting.InvalidPage;
    }
#pragma warning restore CA1062
}

/// <summary>A validated, UTC, microsecond-normalised <c>[From, To)</c> selection for one currency.</summary>
public sealed partial record MoneyReportSelection(Guid? Account, string Currency, DateTimeOffset From, DateTimeOffset To,
    int Limit)
{
    public static readonly string[] Currencies = ["INR"];
    private static readonly TimeSpan MaxSpan = TimeSpan.FromDays(366);

#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public static ErrorOr<MoneyReportSelection> Parse(MoneyReportRequest request)
    {
        if (!Instant(request.From, out var from) || !Instant(request.To, out var to) || from >= to || to - from > MaxSpan
            || request.Currency is not { } currency || !Currencies.Contains(currency, StringComparer.Ordinal))
        {
            return Errors.Reporting.InvalidFilter;
        }

        Guid? account = null;
        if (request.AccountId is { } text)
        {
            if (!Guid.TryParseExact(text, "D", out var id) || id == Guid.Empty)
            {
                return Errors.Reporting.InvalidFilter;
            }

            account = id;
        }
        var limit = ReportingPartitions.DefaultPageSize;
        if (request.Limit is { } size && (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out limit)
            || limit is < 1 or > ReportingPartitions.MaxPageSize))
        {
            return Errors.Reporting.InvalidPage;
        }

        return new MoneyReportSelection(account, currency, from, to, limit);
    }
#pragma warning restore CA1062

    /// <summary>Only an explicit <c>Z</c> or <c>±hh:mm</c> offset is accepted, never a local or unqualified time.</summary>
    private static bool Instant(string? text, out DateTimeOffset value)
    {
        value = default;
        if (text is null || !OffsetQualified().IsMatch(text)
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        var utc = parsed.ToUniversalTime();
        value = new DateTimeOffset(utc.UtcTicks - utc.UtcTicks % 10, TimeSpan.Zero);
        return value.Year is >= 2000 and <= 9998;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex OffsetQualified();
}
