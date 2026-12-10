using System.Globalization;
using ErrorOr;

namespace Intelibill.Licensing.Application.AdminIdentities;

public sealed record AdminSessionCaller(Guid AdminId, Guid SessionId, DateTimeOffset AccessExpiresAt);
public sealed record AdminDeviceSession(Guid Id, bool IsCurrent, DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt, DateTimeOffset AbsoluteExpiresAt);
public sealed record AdminDeviceSessionPage(IReadOnlyList<AdminDeviceSession> Items, string? NextCursor);
public sealed record AdminDeviceSessionSeek(DateTimeOffset CreatedAt, Guid Id)
{
    internal static AdminDeviceSessionSeek? Parse(string cursor)
    {
        if (cursor.Length is < 34 or > 52) return null;
        var parts = cursor.Split('.');
        return parts.Length == 2 && Guid.TryParseExact(parts[1], "N", out var id) && id != Guid.Empty
            && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            && ticks <= DateTimeOffset.MaxValue.Ticks && ticks % 10 == 0
            ? new(new DateTimeOffset(ticks, TimeSpan.Zero), id) : null;
    }

    public override string ToString() => FormattableString.Invariant($"{CreatedAt.UtcTicks}.{Id:N}");
}

/// <summary>The refusals of the device-session routes and of the session store behind them.</summary>
public static class AdminDeviceSessions
{
    public static Error ReasonRequired => Error.Validation("Admin.SessionReasonRequired", "Select a device revocation reason.");
    public static Error InvalidQuery => Error.Validation("Admin.SessionQuery", "Use a valid page size and cursor for your own sessions.");
    public static Error TargetUnavailable => Error.NotFound("Admin.SessionNotFound", "The device session was not found.");
    public static Error RecentMfaRequired =>
        Error.Forbidden("Admin.RecentMfaRequired", "Sign in again with your authenticator to revoke another device.");
}
