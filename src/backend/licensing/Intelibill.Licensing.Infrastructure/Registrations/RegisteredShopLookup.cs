using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Registrations;

public sealed record RegisteredShopRequest(string? Query = null, string? After = null);
public sealed record RegisteredShop(Guid ShopId, string Name, string City, string ShopReference);
public sealed record RegisteredShopPage(IReadOnlyList<RegisteredShop> Items, string? NextCursor);

public sealed class RegisteredShopLookup(LicensingDbContext db, ISubscriptionStatusStore authority,
    IReportingCursorProtector cursors, TimeProvider clock)
{
    private const int PageSize = 25;
    private static readonly Error Denied = Error.Forbidden("ShopRegistration.AccessDenied", "Registration read permission is required.");
    private static readonly Error Invalid = Error.Validation("ShopRegistration.InvalidLookup", "Refresh the registered shop search.");

    public Task<ErrorOr<RegisteredShopPage>> ReadAsync(AdminSessionCaller caller, RegisteredShopRequest? request, CancellationToken ct) =>
        WithReaderAsync<RegisteredShopPage>(caller, async token =>
        {
            if (request is null || request.Query?.Length > 100 || request.Query?.Any(char.IsControl) == true
                || request.After is { Length: 0 or > 2048 }) return Invalid;
            var filter = request.Query?.Trim() ?? "";
            var cursor = Decode(caller, filter, request.After);
            if (request.After is not null && cursor is null) return Invalid;
            return await FetchAsync(caller, filter, cursor, token);
        }, ct);

    public Task<ErrorOr<long>> RevisionAsync(AdminSessionCaller caller, CancellationToken ct) =>
        WithReaderAsync<long>(caller, async token => await db.Database.SqlQueryRaw<long>(
            """SELECT revision AS "Value" FROM public.shop_directory_cursor WHERE singleton""").SingleAsync(token), ct);

    private Task<ErrorOr<T>> WithReaderAsync<T>(AdminSessionCaller caller, Func<CancellationToken, Task<ErrorOr<T>>> read,
        CancellationToken ct) =>
        authority.InProviderTransactionAsync<T>(async token =>
        {
            var (actor, session) = await authority.LockProviderForReadAsync(caller, token);
            var now = clock.GetUtcNow();
            if (actor is not { DeactivatedAt: null, MfaEnrolledAt: not null } || session is null
                || !session.IsLiveAt(now) || caller.AccessExpiresAt <= now)
                return AdminRefreshErrors.SessionEnded;
            if (!actor.Capabilities.HasFlag(AdminCapability.ShopRegistrationsRead)) return Denied;
            await db.Database.ExecuteSqlAsync($"""
                SELECT set_config('app.registration_reader',{caller.AdminId.ToString("D")},true),
                    set_config('app.registration_session',{caller.SessionId.ToString("D")},true)
                """, token);
            var result = await read(token);
            var finishedAt = clock.GetUtcNow();
            return session.IsLiveAt(finishedAt) && finishedAt < caller.AccessExpiresAt ? result : AdminRefreshErrors.SessionEnded;
        }, ct);

    private async Task<RegisteredShopPage> FetchAsync(AdminSessionCaller caller, string filter, Cursor? after, CancellationToken ct)
    {
        var prefix = filter.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
        var rows = await db.Database.SqlQuery<Row>($"""
            SELECT shop_id, name, city, shop_reference, normalized_name FROM public.registered_shops
            WHERE (normalized_name LIKE lower(normalize({prefix})) OR shop_reference = upper({filter}))
                AND ({after == null} OR (normalized_name,shop_id) > ({after?.Name ?? ""},{after?.Id ?? Guid.Empty}))
            ORDER BY normalized_name,shop_id LIMIT {PageSize + 1}
            """).ToListAsync(ct);
        var page = rows.Take(PageSize).Select(s => new RegisteredShop(s.ShopId, s.Name, s.City, s.ShopReference)).ToArray();
        var last = rows.Count > PageSize ? rows[PageSize - 1] : null;
        var cursor = last is null ? null : cursors.Protect("shop-registrations", caller.SessionId,
            JsonSerializer.SerializeToUtf8Bytes(new Cursor(filter, last.NormalizedName, last.ShopId)));
        return new(page, cursor);
    }

    private Cursor? Decode(AdminSessionCaller caller, string filter, string? encoded)
    {
        if (encoded is null || cursors.Unprotect("shop-registrations", caller.SessionId, encoded) is not { } data) return null;
        var decoded = JsonSerializer.Deserialize<Cursor>(data);
        return decoded?.Filter == filter ? decoded : null;
    }

    private sealed record Cursor(string Filter, string Name, Guid Id);
    private sealed record Row(Guid ShopId, string Name, string City, string ShopReference, string NormalizedName);
}
