using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Registrations;
using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Records;

namespace Intelibill.Licensing.Infrastructure.Registrations;

public sealed class RegisteredShopLookup(LicensingDbContext db, ISubscriptionStatusStore authority,
    IReportingCursorProtector cursors, TimeProvider clock) : IRegisteredShopLookup
{
    private const int PageSize = 25;

    public Task<ErrorOr<RegisteredShopPage>> ReadAsync(AdminSessionCaller caller, RegisteredShopRequest? request, CancellationToken ct) =>
        WithReaderAsync<RegisteredShopPage>(caller, async token =>
        {
            if (request is null || request.Query?.Length > 100 || request.Query?.Any(char.IsControl) == true
                || request.After is { Length: 0 or > 2048 })
            {
                return Errors.ShopRegistration.InvalidLookup;
            }

            var filter = request.Query?.Trim() ?? "";
            var cursor = Decode(caller, filter, request.After);
            if (request.After is not null && cursor is null)
            {
                return Errors.ShopRegistration.InvalidLookup;
            }

            return await FetchAsync(caller, filter, cursor, token);
        }, ct);

    public Task<ErrorOr<long>> RevisionAsync(
        AdminSessionCaller caller,
        CancellationToken ct) =>
        WithReaderAsync<long>(
            caller,
            async token => await db.Set<ShopDirectoryCursorRecord>()
        .Where(row => row.Singleton)
        .Select(row => row.Revision)
        .SingleAsync(token),
            ct);

    private Task<ErrorOr<T>> WithReaderAsync<T>(
        AdminSessionCaller caller,
        Func<CancellationToken, Task<ErrorOr<T>>> read,
        CancellationToken ct) =>
        authority.InProviderTransactionAsync<T>(
            async token =>
    {
        var (actor, session) = await authority.LockProviderForReadAsync(caller, token);
        var now = clock.GetUtcNow();
        if (actor is not { DeactivatedAt: null, MfaEnrolledAt: not null }
                || session is null
                || !session.IsLiveAt(now)
                || caller.AccessExpiresAt <= now)
        {
            return Errors.Admin.SessionEnded;
        }

        if (!actor.Capabilities.HasFlag(AdminCapability.ShopRegistrationsRead))
        {
            return Errors.ShopRegistration.AccessDenied;
        }

        await db.SetLocalConfigsAsync(
                [
                (LicensingSessionSetting.RegistrationReader, caller.AdminId.ToString("D")),
                (LicensingSessionSetting.RegistrationSession, caller.SessionId.ToString("D"))],
                token);
        var result = await read(token);
        var finishedAt = clock.GetUtcNow();
        return session.IsLiveAt(finishedAt)
                && finishedAt < caller.AccessExpiresAt ? result : Errors.Admin.SessionEnded;
    },
            ct);

    private async Task<RegisteredShopPage> FetchAsync(
        AdminSessionCaller caller,
        string filter,
        Cursor? after,
        CancellationToken ct)
    {
        var prefix = filter
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
        var query = db.Set<RegisteredShopRecord>()
            .AsNoTracking()
            .Where(
                shop => EF.Functions.Like(
                shop.NormalizedName!,
                LicensingDbContext.Lower(LicensingDbContext.Normalize(prefix)),
                "\\")
                || shop.ShopReference == LicensingDbContext.Upper(filter));
        if (after is not null)
        {
            query = query
                .Where(
                    shop => EF.Functions.GreaterThan(
                    ValueTuple.Create(shop.NormalizedName, shop.ShopId),
                    ValueTuple.Create(after.Name, after.Id)));
        }

        var rows = await query
            .OrderBy(shop => shop.NormalizedName)
            .ThenBy(shop => shop.ShopId)
            .Take(PageSize + 1)
            .Select(
                shop => new Row(shop.ShopId, shop.Name, shop.City, shop.ShopReference, shop.NormalizedName!))
            .ToListAsync(ct);
        var page = rows
            .Take(PageSize)
            .Select(s => new RegisteredShop(s.ShopId, s.Name, s.City, s.ShopReference)).ToArray();
        var last = rows.Count > PageSize ? rows[PageSize - 1] : null;
        var cursor = last is null ? null : cursors.Protect(
                "shop-registrations",
                caller.SessionId,
                JsonSerializer.SerializeToUtf8Bytes(new Cursor(filter, last.NormalizedName, last.ShopId)));
        return new(page, cursor);
    }

    private Cursor? Decode(AdminSessionCaller caller, string filter, string? encoded)
    {
        if (encoded is null || cursors.Unprotect("shop-registrations", caller.SessionId, encoded) is not { } data)
        {
            return null;
        }

        var decoded = JsonSerializer.Deserialize<Cursor>(data);
        return decoded?.Filter == filter ? decoded : null;
    }

    private sealed record Cursor(string Filter, string Name, Guid Id);
    private sealed record Row(Guid ShopId, string Name, string City, string ShopReference, string NormalizedName);
}
