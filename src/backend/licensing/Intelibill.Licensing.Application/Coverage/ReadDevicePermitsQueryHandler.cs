using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// Provider read of device contact and outstanding offline permission. A live, MFA-enrolled administrator on a
/// live session needs the persisted Support, Licensing Manager or Security Administrator grant, re-read under
/// lock. Only signed merchant observations are read; no merchant business data exists on this side.
/// </summary>
public sealed class ReadDevicePermitsQueryHandler(ISubscriptionStatusStore store, IDevicePermitObservationReader reader,
    SubscriptionStatusClocks clocks)
{
    public const int PageSize = 50;
    public const string QueuesUnknown = "Unknown";
    private const AdminCapability Readers =
        AdminCapability.Support | AdminCapability.LicensingManager | AdminCapability.SecurityAdministrator;

    public Task<ErrorOr<AccountDevicePermits>> Handle(ReadDevicePermitsQuery query, CancellationToken ct)
    {
        var (caller, account, shop, after) = query;
        return store.InProviderTransactionAsync<AccountDevicePermits>(async token =>
        {
            var cursor = ParseCursor(after);
            if (account == Guid.Empty || shop == Guid.Empty || after is not null && cursor is null)
            {
                return Errors.Status.ShopNotFound;
            }

            if (await AuthorizeAsync(caller, token) is { } refusal)
            {
                return refusal;
            }

            await store.UseAccountAsync(account, token);
            var evaluatedAt = SubscriptionStatusProjection.EvaluationInstant(clocks.Status);
            var page = await reader.ReadAsync(account, shop, evaluatedAt, cursor, PageSize + 1, token);
            if (page is null)
            {
                return Errors.Status.ShopNotFound;
            }

            var devices = page.Devices.Take(PageSize).Select(row => Project(row, evaluatedAt)).ToList();
            var next = page.Devices.Count > PageSize ? $"{devices[^1].ShopId:D}.{devices[^1].DeviceRef}" : null;
            return new AccountDevicePermits(account, evaluatedAt, QueuesUnknown, page.ObservedSince, devices, next);
        }, ct);
    }

    /// <summary>Half-open: a permit is outstanding strictly before its end.</summary>
    private static DevicePermitStatus Project(DevicePermitRow row, DateTimeOffset evaluatedAt) =>
        new(row.ShopId, row.ShopName, row.DeviceRef, row.LastContactAt, row.LastSynchronizedAt, row.LastPermitIssuedAt,
            row.KnownPermitEnd is { } end && evaluatedAt < end, row.KnownPermitEnd, row.OutstandingPermits, row.Limit,
            row.AccountRevision, row.ShopRevision, row.AuthorityVerifiedAt);

    private static (Guid Shop, string Device)? ParseCursor(string? after)
    {
        if (after?.Split('.') is not [var shop, { Length: 64 } device] || !Guid.TryParseExact(shop, "D", out var id) ||
            !device.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            return null;
        }

        return (id, device);
    }

    /// <summary>Live authority under the identity → session lock order.</summary>
    private async Task<Error?> AuthorizeAsync(AdminSessionCaller caller, CancellationToken ct)
    {
        var (actor, session) = await store.LockProviderForReadAsync(caller, ct);
        var now = clocks.Session.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        return (actor.Capabilities & Readers) == 0 ? Errors.Status.DevicePermitAccessDenied : null;
    }
}
