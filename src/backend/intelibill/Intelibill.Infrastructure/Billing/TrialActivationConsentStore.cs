using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Features.Billing;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Infrastructure.Billing;

internal sealed partial class TrialActivationConsentStore(ApplicationDbContext db, ShopAffiliationConsentStore authority,
    [FromKeyedServices(ShopTrialsV1.DeliverySection)] TimeProvider clock)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal Task<ErrorOr<int>> CountMembersAsync(MerchantBillingCaller caller, Guid shop, CancellationToken ct) =>
        WithOwnerAsync<int>(caller, shop, async (_, token) => await CountAsync(shop, token), ct);

    internal Task<ErrorOr<ShopTrialOperationV1>> AcceptAsync(MerchantBillingCaller caller, Guid shop,
        ShopTrialAcceptanceV1? request, CancellationToken ct) =>
        WithOwnerAsync<ShopTrialOperationV1>(caller, shop, (owner, token) => RecordAsync(shop, owner, request, token), ct);

    internal Task<ErrorOr<ShopTrialOperationV1>> ReadAsync(MerchantBillingCaller caller, Guid shop, Guid key, CancellationToken ct) =>
        WithOwnerAsync<ShopTrialOperationV1>(caller, shop, async (owner, token) =>
            await FindAsync(shop, owner.ActorId, key, token) is { } row
                ? ToResult(row) : Errors.Trial.OperationNotFound, ct);

    private async Task<ErrorOr<T>> WithOwnerAsync<T>(MerchantBillingCaller caller, Guid shop,
        Func<ShopAffiliationConsentStore.LiveOwner, CancellationToken, Task<ErrorOr<T>>> action, CancellationToken ct)
    {
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            if (await authority.LockOwnerAsync(caller, shop, ct) is not { } owner)
            {
                return Errors.Trial.OwnerRequired;
            }

            var result = await action(owner, ct);
            if (!result.IsError)
            {
                await tx.CommitAsync(ct);
            }

            return result;
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return MerchantBillingErrors.Unavailable;
        }
    }

    private async Task<ErrorOr<ShopTrialOperationV1>> RecordAsync(
        Guid shop,
        ShopAffiliationConsentStore.LiveOwner owner,
        ShopTrialAcceptanceV1? request,
        CancellationToken ct)
    {
        if (!ShopTrialsV1.Valid(request))
        {
            return Errors.Trial.AcceptanceRequired;
        }

        var accepted = request!;
        if (await FindAsync(shop, owner.ActorId, accepted.OperationKey, ct) is { } existing)
        {
            return Consent(existing).Acceptance == accepted ? ToResult(existing) : MerchantBillingErrors.PayloadMismatch;
        }

        if (await HasPendingAsync(shop, ct))
        {
            return Errors.Trial.OperationPending;
        }

        var now = clock.GetUtcNow();
        var at = new DateTimeOffset(now.UtcTicks - now.UtcTicks % 10, TimeSpan.Zero);
        var members = await CountAsync(shop, ct);
        var consent = new ShopTrialConsentV1(
                Guid.NewGuid(),
                shop,
                owner.ActorId,
                owner.MembershipId,
                owner.Version,
                members,
                at,
                accepted);
        {
            var statementRow = CreateShopTrialConsentRecordForRecord(consent, shop, owner, accepted, at, members);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            await statementWrite.SaveChangesAsync(ct);
        }

        return new ShopTrialOperationV1(
                accepted.OperationKey,
                "Pending",
                null,
                at,
                at.AddDays(ShopTrialsV1.DurationDays));
    }

    private Task<bool> HasPendingAsync(Guid shop, CancellationToken ct) =>
        db.SelectScalar(
            () => ((
        from c in db.Set<Intelibill.Infrastructure.Data.Records.ShopTrialConsentRecord>()
        .AsNoTracking()
        where ((c.ShopId == shop)
            && !((
            from r in db.Set<Intelibill.Infrastructure.Data.Records.ShopTrialReceiptRecord>()
        .AsNoTracking()
            where (r.EventId == c.EventId)
            select 1)).Any())
        select 1)).Any())
        .SingleAsync(ct);

    private Task<int> CountAsync(Guid shop, CancellationToken ct) =>
        db.ShopMemberships.CountAsync(member => member.ShopId == shop && member.Status == MembershipStatus.Active, ct);

    private Task<ConsentRow?> FindAsync(Guid shop, Guid actor, Guid operation, CancellationToken ct) =>
        (
        from c in db.Set<Intelibill.Infrastructure.Data.Records.ShopTrialConsentRecord>()
        .AsNoTracking()
        from r in db.Set<Intelibill.Infrastructure.Data.Records.ShopTrialReceiptRecord>()
        .AsNoTracking()
        .Where(r => (r.EventId == c.EventId)).DefaultIfEmpty()
        where (((c.ShopId == shop)
            && (c.ActorId == actor))
            && (c.OperationKey == operation))
        select new ConsentRow(c.Payload, r.Status, r.Reason))
        .SingleOrDefaultAsync(ct);

    private static ShopTrialConsentV1 Consent(ConsentRow row) => JsonSerializer.Deserialize<ShopTrialConsentV1>(row.Payload, Json)!;

    private static ShopTrialOperationV1 ToResult(ConsentRow row)
    {
        var consent = Consent(row);
        return new(consent.Acceptance.OperationKey, row.Status ?? "Pending", row.Reason,
            consent.AcceptedAt, consent.AcceptedAt.AddDays(ShopTrialsV1.DurationDays));
    }

    private sealed record ConsentRow(string Payload, string? Status, string? Reason);
}
