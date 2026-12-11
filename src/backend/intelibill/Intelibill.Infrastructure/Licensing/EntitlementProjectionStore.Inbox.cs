using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using System.Text.Json;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Features.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Policies;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Licensing;

public sealed partial class EntitlementProjectionStore
{

    internal async Task<ErrorOr<Success>> EnterAsync(Guid account, Guid shop, CancellationToken ct)
    {
        // These delivery transactions also bound their later inbox, evidence and outbox writes.
        await db.SetLockTimeoutAsync(LockWait.Brief, ct);
        await db.SetLocalConfigsAsync(
                [("app.active_shop_id", shop.ToString("D")), ("app.entitlement_account_id", account.ToString("D"))],
                ct);
        return await fence.EnterProjectionAsync(account, shop, ct);
    }

    internal async Task<bool> ConsumeAsync(VerifiedServiceAssertion proof, CancellationToken ct)
    {
        if (clock.GetUtcNow() >= proof.ExpiresAt)
        {
            return false;
        }

        await db.SetLocalConfigAsync("app.entitlement_replay_id", proof.ReplayId.ToString("D"), ct);
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var count = await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.entitlement_request_uses (replay_id, expires_at) VALUES ({proof.ReplayId}, {proof.ExpiresAt})
                            ON CONFLICT (replay_id) DO NOTHING
                            """,
                ct);
        return count == 1
                && clock.GetUtcNow() < proof.ExpiresAt;
    }

    private async Task<bool> HasBindingAsync(EntitlementSnapshotV1 snapshot, ShopLicenseState? prior, CancellationToken ct)
    {
        if (prior is not null
                && (prior.AccountId != snapshot.AccountId
                || prior.AffiliationRequestId != snapshot.AffiliationRequestId))
        {
            return false;
        }
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var original = await db.Database.SqlQuery<bool>(
                $"""
                                    SELECT EXISTS (SELECT FROM public.shop_affiliation_consent_events e
                                        LEFT JOIN public.shop_affiliation_delivery_receipts r ON r.event_id = e.id
                                        WHERE e.shop_id = {snapshot.ShopId} AND e.account_id = {snapshot.AccountId}
                                            AND e.request_id = {snapshot.AffiliationRequestId} AND e.kind = 'Accepted'
                                            AND r.status IS DISTINCT FROM 'NeedsReview') AS "Value"
                                    """)
            .SingleAsync(ct);
        if (original
                || prior is null)
        {
            return original;
        }

        return await db.Set<MerchantTransferDecisionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((persistedRow.ShopId == snapshot.ShopId
                && persistedRow.DestinationAccountId == snapshot.AccountId)
                && persistedRow.TransferId == snapshot.AffiliationRequestId)
                && persistedRow.Outcome == "Consumed"))
            .AnyAsync(ct);
    }

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    private async Task<bool> ReserveInboxAsync(
        EntitlementSnapshotV1 snapshot,
        string digest,
        byte[] receipt,
        CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync(
            $"""
                            INSERT INTO public.entitlement_snapshot_inbox (event_id, account_id, shop_id, digest, acknowledgement)
                            VALUES ({snapshot.EventId}, {snapshot.AccountId}, {snapshot.ShopId}, {digest}, {receipt})
                            ON CONFLICT (event_id) DO NOTHING
                            """,
            ct) == 1;

    private sealed record InboxRow(string Digest, byte[] Acknowledgement);

}
