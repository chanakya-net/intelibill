using System.Buffers.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// Live provider authority for reporting reads, re-read under the identity → session lock order inside the
/// response's own transaction. The sections returned are derived from the persisted grant, never the token.
/// </summary>
public static class ReportingReadScope
{
    private static readonly (string Partition, AdminCapability Readers)[] Sections =
    [
        (ReportingPartitions.Access, AdminCapability.Support | AdminCapability.Billing | AdminCapability.LicensingManager),
        (ReportingPartitions.Commercial, AdminCapability.Billing | AdminCapability.LicensingManager),
        (ReportingPartitions.Restrictions, AdminCapability.Support | AdminCapability.SecurityAdministrator),
        (ReportingPartitions.Closures, AdminCapability.Support | AdminCapability.Billing | AdminCapability.LicensingManager),
        (ReportingPartitions.Devices,
            AdminCapability.Support | AdminCapability.LicensingManager | AdminCapability.SecurityAdministrator),
        (ReportingPartitions.Propagation, AdminCapability.Support | AdminCapability.Billing | AdminCapability.LicensingManager
            | AdminCapability.SecurityAdministrator),
    ];

    public static async Task<ErrorOr<string[]>> AuthorizeAsync(ISubscriptionStatusStore store, TimeProvider sessionClock,
        AdminSessionCaller caller, CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderAsync(caller, ct);
        var now = sessionClock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
            return AdminRefreshErrors.SessionEnded;
        var partitions = Sections.Where(section => (actor.Capabilities & section.Readers) != 0)
            .Select(section => section.Partition).ToArray();
        return partitions.Length == 0 ? ReportingErrors.Denied : partitions;
    }

    public static bool ValidPage(Guid account, Guid? shop, int limit) =>
        account != Guid.Empty && shop != Guid.Empty && limit is >= 1 and <= ReportingPartitions.MaxPageSize;
}

/// <summary>
/// Versioned continuation. It carries no authority: every field is re-validated against the live grant and the
/// current snapshot, so an edited cursor can only restart or seek within what the caller may already read.
/// </summary>
public sealed record ReportingCursor(int V, string Kind, Guid Account, Guid? Shop, string[] Partitions,
    string? Fingerprint = null, Guid? LastShop = null, DateTimeOffset? FenceAt = null, string? FenceKey = null,
    long? FenceCount = null, DateTimeOffset? LastAt = null, string? LastKey = null)
{
    private const int MaxLength = 2048;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Encode() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(this, Json));

    /// <summary>Null when absent; an error when malformed or minted for another query, account or shop.</summary>
    public static ErrorOr<ReportingCursor?> Decode(string? value, string kind, Guid account, Guid? shop)
    {
        if (value is null) return (ReportingCursor?)null;
        ReportingCursor? cursor = null;
        try
        {
            if (value.Length is > 0 and <= MaxLength && Base64Url.IsValid(value))
                cursor = JsonSerializer.Deserialize<ReportingCursor>(Base64Url.DecodeFromChars(value), Json);
        }
        catch (JsonException)
        {
            cursor = null;
        }
        return cursor is { V: 1, Partitions: not null } && cursor.Kind == kind && cursor.Account == account && cursor.Shop == shop
            ? cursor : ReportingErrors.InvalidPage;
    }

    public bool SameView(string[] partitions) => Partitions.SequenceEqual(partitions);
}
