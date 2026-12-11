using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Licensing;

public sealed partial class EntitlementProjectionStore
{

    private async Task<ErrorOr<Success>> EnterSnapshotAsync(EntitlementSnapshotV1 s, CancellationToken ct)
    {
        if (s.EventId != s.AffiliationRequestId)
        {
            return await EnterAsync(s.AccountId, s.ShopId, ct);
        }

        await db.SetLocalConfigsAsync(
                [
                ("lock_timeout", DatabaseLockTimeouts.Value(db, LockWait.Brief)),
                ("app.active_shop_id", s.ShopId.ToString("D")),
                ("app.entitlement_account_id", s.AccountId.ToString("D"))],
                ct);
        var source = await db.Set<MerchantTransferDecisionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((persistedRow.ShopId == s.ShopId
                && persistedRow.TransferId == s.AffiliationRequestId)
                && persistedRow.DestinationAccountId == s.AccountId)
                && persistedRow.Outcome == "Consumed"))
            .Select(persistedRow => (Guid?)persistedRow.SourceAccountId)
            .SingleOrDefaultAsync(ct);
        if (source is null)
        {
            return await EnterAsync(s.AccountId, s.ShopId, ct);
        }

        foreach (var id in new[]
        {
            source.Value,
            s.AccountId
        }.Order())
        {
            await db.TakeMerchantLicenceFence(id, null, false)
                .SingleAsync(ct);
        }

        await db.TakeMerchantLicenceFence(null, s.ShopId, false)
            .SingleAsync(ct);
        return Result.Success;
    }

    private async Task<bool> MayActivateTransferAsync(EntitlementSnapshotV1 s, ShopLicenseState predecessor, CancellationToken ct)
    {
        if (s.EventId != s.AffiliationRequestId
                || s.Shop is not { } next
                || next.Revision <= predecessor.Revision)
        {
            return false;
        }

        var bytes = await (
            from persistedRow22 in db.Set<Intelibill.Infrastructure.Data.Records.MerchantTransferDecisionRecord>()
            .AsNoTracking()
            where (((((((persistedRow22.TransferId == s.EventId)
                && (persistedRow22.ShopId == s.ShopId))
                && (persistedRow22.DestinationAccountId == s.AccountId))
                && (persistedRow22.SourceAccountId == predecessor.AccountId))
                && (persistedRow22.AffiliationId == predecessor.AffiliationRequestId))
                && (persistedRow22.Outcome == "Consumed"))
                && !((
                from a in db.Set<Intelibill.Infrastructure.Data.Records.MerchantTransferDecisionRecord>()
            .AsNoTracking()
                where ((a.TransferId == s.EventId)
                && (a.Outcome == "Aborted"))
                select 1)).Any())
            select persistedRow22.Command)
            .SingleOrDefaultAsync(ct);
        if (bytes is null)
        {
            return false;
        }

        var c = JsonSerializer.Deserialize<TransferCommandV1>(bytes, EntitlementSnapshotsV1.Json)!;
        var now = EntitlementSnapshotsV1.Instant(businessClock ?? clock);
        if (now < c.CutoverAt
                || next.StartsAt < c.CutoverAt
                || next.AccessEndsAt > c.PaidThroughAt
                || next.MemberAllowance > c.MemberAllowance)
        {
            return false;
        }
        // Owner consent, owner epoch, permits and active members were verified under the same fence at Consume.
        // Once licensing commits on that receipt, later local owner changes must not veto successor activation.
        return true;
    }

    // An earlier stamp corrects a signing-time error of the saved head. Only an original binding may correct it:
    // the shop keeps its account, and that account's acceptance by this shop is on record. Without the prior
    // proofs the review treats the earlier stamp as a conflict.
    private async Task<bool> MayCorrectStampAsync(
        EntitlementSnapshotV1 s,
        ShopLicenseState? shop,
        CancellationToken ct) =>
        (shop is null
            || shop.AccountId == s.AccountId)
            && await db.Set<ShopAffiliationConsentEventRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.ShopId == s.ShopId
            && persistedRow.AccountId == s.AccountId)
            && persistedRow.Kind == "Accepted"))
        .AnyAsync(ct);
}
