using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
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
        (ReportingPartitions.Finance, AdminCapability.Billing),
        (ReportingPartitions.CoverageReview, AdminCapability.LicensingManager),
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
        var grant = await AuthorizeUntilAsync(store, sessionClock, caller, ct);
        return grant.IsError ? grant.Errors : grant.Value.Partitions;
    }

#pragma warning disable CA1062 // An explicit null guard on caller and sessionClock and store would change exception behavior.
    /// <summary>
    /// The sections and the instant the locked session stops authorizing them: the earliest of the access token's
    /// expiry and the session's idle and absolute ends. A read must finish before it to return any fact.
    /// </summary>
    public static async Task<ErrorOr<ReportingGrant>> AuthorizeUntilAsync(ISubscriptionStatusStore store,
        TimeProvider sessionClock, AdminSessionCaller caller, CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderForReadAsync(caller, ct);
        var now = sessionClock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        var partitions = Sections.Where(section => (actor.Capabilities & section.Readers) != 0)
            .Select(section => section.Partition).ToArray();
        if (partitions.Length == 0)
        {
            return Errors.Reporting.AccessDenied;
        }

        var idleEnd = session.LastSeenAt + AdminSession.IdleLifetime;
        var deadline = new[] { caller.AccessExpiresAt, session.AbsoluteEnd, idleEnd }.Min();
        return new ReportingGrant(partitions, deadline);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on caller and sessionClock and store would change exception behavior.
    /// <summary>
    /// Live provider authority for access and delivery attention. Keeps existing reporting permission sets intact
    /// while admitting PlatformOwner strictly for reviewed provider-identity recovery.
    /// </summary>
    public static async Task<ErrorOr<AccessAttentionGrant>> AuthorizeAccessAttentionAsync(
        ISubscriptionStatusStore store,
        TimeProvider sessionClock,
        AdminSessionCaller caller,
        CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderForReadAsync(caller, ct);
        var now = sessionClock.GetUtcNow();
        if (session is null
            || now >= caller.AccessExpiresAt
            || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        var allowedKinds = AccessAttentionKinds.AllowedFor(actor.Capabilities);
        if (allowedKinds.Length == 0)
        {
            return Errors.Reporting.AccessDenied;
        }

        var idleEnd = session.LastSeenAt + AdminSession.IdleLifetime;
        var deadline = new[] { caller.AccessExpiresAt, session.AbsoluteEnd, idleEnd }.Min();
        return new AccessAttentionGrant(actor.Capabilities, allowedKinds, deadline);
    }
#pragma warning restore CA1062

    public static bool ValidPage(Guid account, Guid? shop, int limit) =>
        account != Guid.Empty && shop != Guid.Empty && limit is >= 1 and <= ReportingPartitions.MaxPageSize;
}

/// <summary>Live reporting sections and the instant the locked session stops authorizing them.</summary>
public sealed record ReportingGrant(string[] Partitions, DateTimeOffset Deadline);

/// <summary>Live access-attention capabilities, visible kinds and session deadline under lock.</summary>
public sealed record AccessAttentionGrant(
    AdminCapability Capabilities,
    string[] AllowedKinds,
    DateTimeOffset Deadline);

/// <summary>
/// Purpose-bound integrity protection for reporting continuations, keyed by query kind and account. Unprotect
/// answers null for any tampered, foreign or malformed token instead of throwing.
/// </summary>
public interface IReportingCursorProtector
{
    string Protect(string kind, Guid account, byte[] payload);

    byte[]? Unprotect(string kind, Guid account, string token);
}

/// <summary>
/// Versioned, integrity-protected continuation. It carries no authority: every field is re-validated against the
/// live grant and the current snapshot, so even a valid cursor can only restart or seek within what the caller may read.
/// </summary>
public sealed record ReportingCursor(int V, string Kind, Guid Account, Guid? Shop, string[] Partitions,
    string? Fingerprint = null, Guid? LastShop = null, DateTimeOffset? FenceAt = null, string? FenceKey = null,
    long? FenceCount = null, DateTimeOffset? LastAt = null, string? LastKey = null)
{
    private const int MaxLength = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

#pragma warning disable CA1062 // An explicit null guard on protector would change exception behavior.
    public string Encode(IReportingCursorProtector protector) =>
        protector.Protect(Kind, Account, JsonSerializer.SerializeToUtf8Bytes(this, Json));
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on protector would change exception behavior.
    /// <summary>Null when absent; an error when tampered, malformed or minted for another query, account or shop.</summary>
    public static ErrorOr<ReportingCursor?> Decode(IReportingCursorProtector protector, string? value, string kind, Guid account,
        Guid? shop)
    {
        if (value is null)
        {
            return (ReportingCursor?)null;
        }

        ReportingCursor? cursor = null;
        try
        {
            if (value.Length is > 0 and <= MaxLength && protector.Unprotect(kind, account, value) is { } payload)
            {
                cursor = JsonSerializer.Deserialize<ReportingCursor>(payload, Json);
            }
        }
        catch (JsonException)
        {
            cursor = null;
        }
        return cursor is { V: 1, Partitions: not null } && cursor.Kind == kind && cursor.Account == account && cursor.Shop == shop
            ? cursor : Errors.Reporting.InvalidPage;
    }
#pragma warning restore CA1062

    public bool SameView(string[] partitions) => Partitions.SequenceEqual(partitions);
}
