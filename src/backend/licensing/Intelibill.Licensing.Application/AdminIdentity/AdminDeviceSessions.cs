using System.Globalization;

namespace Intelibill.Licensing.Application.AdminIdentities;

public sealed record AdminSessionCaller(Guid AdminId, Guid SessionId, DateTimeOffset AccessExpiresAt);
public sealed record AdminDeviceSession(Guid Id, bool IsCurrent, DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt, DateTimeOffset AbsoluteExpiresAt);
public sealed record AdminDeviceSessionPage(IReadOnlyList<AdminDeviceSession> Items, string? NextCursor);
public sealed record AdminDeviceSessionSeek(DateTimeOffset CreatedAt, Guid Id)
{
    internal static AdminDeviceSessionSeek? Parse(string cursor)
    {
        if (cursor.Length is < 34 or > 52)
        {
            return null;
        }

        var parts = cursor.Split('.');
        return parts.Length == 2 && Guid.TryParseExact(parts[1], "N", out var id) && id != Guid.Empty
            && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            && ticks <= DateTimeOffset.MaxValue.Ticks && ticks % 10 == 0
            ? new(new DateTimeOffset(ticks, TimeSpan.Zero), id) : null;
    }

    public override string ToString() => FormattableString.Invariant($"{CreatedAt.UtcTicks}.{Id:N}");
}
