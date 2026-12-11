using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Catalogue;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Catalogue;

public sealed class BillingChangeStampReader(LicensingDbContext db, ICataloguePublicationApproval approval, TimeProvider clock)
    : IBillingChangeStampReader
{

    // This short-lived assertion can only observe two opaque stamps. Every request rechecks the live account authority.
    // No replay ledger row or commercial data read is required, and the database rejects writes in this transaction.
#pragma warning disable CA1062 // An explicit null guard on proof would change exception behavior.
    public async Task<ErrorOr<BillingChangeStampsV1>> ReadAsync(VerifiedBillingDelegation proof, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (proof.ActorId == Guid.Empty
                || proof.AccountId == Guid.Empty
                || proof.Method != "GET"
                || proof.BodySha256 != MerchantBillingDelegationV1.EmptyBodySha256
                || proof.Action != BillingChangeStampsV1.Action(proof.AccountId)
                || proof.Path != BillingChangeStampsV1.Path(proof.AccountId)
                || now < proof.IssuedAt
                || now >= proof.ExpiresAt
                || proof.ExpiresAt - proof.IssuedAt > TimeSpan.FromSeconds(BillingChangeStampsV1.LifetimeSeconds))
        {
            return Errors.Billing.DelegationInvalid;
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.SetReadOnlyAsync(ct);
            await db.SetLocalConfigsAsync(
                    [
                    (LicensingSessionSetting.BillingAccountId, proof.AccountId?.ToString("D") ?? ""),
                    (LicensingSessionSetting.BillingActorId, proof.ActorId.ToString("D")),
                    (LicensingSessionSetting.BillingChangeObserver, "on")],
                    ct);
            // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics
            // until converted.
            var catalogue = approval.PublicFixtureFilter is { } filter ? await db.Database.SqlQuery<string>(
                    $"""
                                            SELECT replace(stamp::text,'-','') AS "Value" FROM public.billing_catalogue_change_versions
                                            WHERE development_fixture={filter}
                                            """)
                .SingleAsync(ct) : "disabled";
            var stamp = proof.AccountId is { } account ? await ReadAccountAsync(account, proof.ActorId, ct) : null;
            var memberships = proof.AccountId is null ? await db.Set<BillingActorChangeVersionRecord>()
                .AsNoTracking()
                .Where(persistedRow => persistedRow.ActorId == proof.ActorId)
                .Select(persistedRow => (Guid?)persistedRow.Stamp)
                .SingleOrDefaultAsync(ct) ?? Guid.Empty : (Guid?)null;
            if (proof.AccountId.HasValue
                    && stamp is null)
            {
                return Errors.Billing.AccountAccessDenied;
            }

            if (clock.GetUtcNow() >= proof.ExpiresAt)
            {
                return Errors.Billing.DelegationInvalid;
            }

            await tx.CommitAsync(ct);
            return new BillingChangeStampsV1(catalogue, stamp?.ToString("N"), memberships?.ToString("N"));
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            return Errors.Billing.DelegationUnavailable;
        }
    }
#pragma warning restore CA1062

    // Raw SQL reason: Pending EF conversion: preserve the ordered PostgreSQL evidence digest within the existing statement snapshot.
    private Task<Guid?> ReadAccountAsync(Guid account, Guid actor, CancellationToken ct) =>
        db.Database.SqlQuery<Guid?>($"""
            SELECT coalesce(CASE WHEN m.role=1 THEN md5(coalesce(v.stamp::text,'') || '/' || coalesce(private.stamp::text,''))::uuid
                ELSE v.stamp END,
                '00000000-0000-0000-0000-000000000000'::uuid) AS "Value"
            FROM public.billing_account_members m
            LEFT JOIN public.billing_change_versions v ON v.account_id=m.account_id AND v.owner_only=(m.role=1)
            LEFT JOIN public.billing_order_actor_stamps private ON private.account_id=m.account_id AND private.actor_id=m.merchant_user_id
            WHERE m.account_id={account} AND m.merchant_user_id={actor} AND m.status=1 AND m.role IN (1,2)
            """).SingleOrDefaultAsync(ct);
}
