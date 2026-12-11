using System.Globalization;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>A page of the caller's own device sessions, after the page size and cursor are checked.</summary>
public sealed class ListAdminDeviceSessionsQueryHandler(IAdminSessionStore sessions)
{
    public Task<ErrorOr<AdminDeviceSessionPage>> Handle(ListAdminDeviceSessionsQuery query, CancellationToken token)
    {
        var (caller, size, cursor) = query;
        var pageSize = 25;
        if (size is not null && (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out pageSize)
            || pageSize is < 1 or > 100))
        {
            return Task.FromResult<ErrorOr<AdminDeviceSessionPage>>(Errors.Admin.SessionQuery);
        }

        var seek = cursor is null ? null : AdminDeviceSessionSeek.Parse(cursor);
        return cursor is not null && seek is null
            ? Task.FromResult<ErrorOr<AdminDeviceSessionPage>>(Errors.Admin.SessionQuery)
            : sessions.ListDevicesAsync(caller, pageSize, seek, token);
    }
}
