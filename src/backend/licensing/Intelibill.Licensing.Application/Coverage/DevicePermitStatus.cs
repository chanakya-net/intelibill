namespace Intelibill.Licensing.Application.Coverage;

/// <summary>What was observed for one device, aggregated over its retained observations.</summary>
public sealed record DevicePermitRow(Guid ShopId, string ShopName, string DeviceRef, DateTimeOffset LastContactAt,
    DateTimeOffset? LastSynchronizedAt, DateTimeOffset? LastPermitIssuedAt, DateTimeOffset? KnownPermitEnd,
    int OutstandingPermits, string? Limit, long? AccountRevision, long? ShopRevision, DateTimeOffset? AuthorityVerifiedAt);

public sealed record DevicePermitPage(IReadOnlyList<DevicePermitRow> Devices, DateTimeOffset? ObservedSince);

public interface IDevicePermitObservationReader
{
    /// <summary>Null when <paramref name="shop"/> is named and is not affiliated with the account now.</summary>
    Task<DevicePermitPage?> ReadAsync(Guid account, Guid? shop, DateTimeOffset evaluatedAt, (Guid Shop, string Device)? after,
        int take, CancellationToken ct);
}

/// <summary>
/// One device as the provider may know it. <c>LastContactAt</c> is the merchant server's latest observation of
/// either kind; <c>LastSynchronizedAt</c> is only ever an offline upload that server received (null when none was
/// observed, never a permit's time); <c>KnownPermitEnd</c> is the latest end among the permits it issued.
/// </summary>
public sealed record DevicePermitStatus(Guid ShopId, string ShopName, string DeviceRef, DateTimeOffset LastContactAt,
    DateTimeOffset? LastSynchronizedAt, DateTimeOffset? LastPermitIssuedAt, bool Outstanding, DateTimeOffset? KnownPermitEnd,
    int OutstandingPermits, string? Limit, long? AccountRevision, long? ShopRevision, DateTimeOffset? AuthorityVerifiedAt);

/// <summary>
/// <c>DisconnectedQueues</c> is always <c>Unknown</c>: invoices a device has issued and not yet uploaded are
/// never visible here. <c>ObservedSince</c> is the account's earliest retained observation (null when there is
/// none): devices that last made contact before reporting began are absent, which proves nothing about them.
/// </summary>
public sealed record AccountDevicePermits(Guid AccountId, DateTimeOffset EvaluatedAt, string DisconnectedQueues,
    DateTimeOffset? ObservedSince, IReadOnlyList<DevicePermitStatus> Devices, string? NextCursor);
