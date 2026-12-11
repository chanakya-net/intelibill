using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Application.Entitlements;
using System.Text.Json;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

/// <summary>Freezes source facts inside the writer's existing account-fenced transaction.</summary>
internal sealed partial class EntitlementPublisher(LicensingDbContext db, ISubscriptionAccessFactsReader reader,
    [FromKeyedServices(SubscriptionStatusRegistration.ClockKey)] TimeProvider lifecycle, TimeProvider deliveryClock)
    : IEntitlementPublisher
{
    internal DateTimeOffset Now => EntitlementSnapshotsV1.Instant(lifecycle);

    public async Task PublishAsync(Guid account, Guid shop, CancellationToken ct, DateTimeOffset? evaluatedAt = null)
    {
        if (!await PublishAsync(account, shop, reconcile: false, ct, evaluatedAt))
        {
            throw new InvalidOperationException("A committed entitlement source requires an affiliation.");
        }
    }

    internal async Task<bool> PublishAsync(Guid account, Guid shop, bool reconcile, CancellationToken ct,
        DateTimeOffset? evaluatedAt = null) => await AppendSnapshotAsync(account, shop, reconcile, evaluatedAt, ct) is not null;

    internal Task<EntitlementSnapshotV1> PublishSuspensionAsync(Guid account, Guid shop, DateTimeOffset at, CancellationToken ct) =>
        PublishShopChangeAsync(account, shop, at, ct);

    internal async Task<EntitlementSnapshotV1> PublishShopChangeAsync(Guid account, Guid shop, DateTimeOffset at, CancellationToken ct) =>
        await AppendSnapshotAsync(account, shop, false, at, ct)
        ?? throw new InvalidOperationException("A shop change requires the selected affiliation.");

    internal async Task PublishClosureAsync(Guid account, Guid shop, Guid eventId, CancellationToken ct)
    {
        if (await AppendSnapshotAsync(account, shop, false, null, ct, eventId) is null)
        {
            throw new InvalidOperationException("Closure publication requires an affiliation.");
        }
    }

    internal async Task PublishReopeningAsync(Guid account, Guid shop, DateTimeOffset at, Guid eventId, CancellationToken ct)
    {
        if (await AppendSnapshotAsync(account, shop, false, at, ct, eventId) is null)
        {
            throw new InvalidOperationException("Reopening publication requires an affiliation.");
        }
    }

    private async Task<EntitlementSnapshotV1?> AppendSnapshotAsync(
        Guid account,
        Guid shop,
        bool reconcile,
        DateTimeOffset? evaluatedAt,
        CancellationToken ct,
        Guid? eventId = null)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Entitlement publication requires the owning transaction.");
        }

        await db.SetLocalConfigAsync(LicensingSessionSetting.StatusShopId, shop.ToString("D"), ct);
        var now = evaluatedAt is { } at ? new DateTimeOffset(at.UtcTicks - at.UtcTicks % 10, TimeSpan.Zero) : Now;
        var request = await (
            from persistedRow146 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.CurrentShopAffiliationsView>()
            .AsNoTracking()
            where ((persistedRow146.ShopId != null
                && persistedRow146.ShopId == shop)
                && (persistedRow146.AccountId != null
                && persistedRow146.AccountId == account))
            select (Guid)persistedRow146.RequestId!)
            .SingleOrDefaultAsync(ct);
        if (request == Guid.Empty
                || await reader.ReadShopAsync(shop, ct, now) is not { } coverage
                || coverage.AccountId != account)
        {
            return null;
        }

        var accountHead = await ReadAccountAsync(account, reconcile, now, ct);
        var term = SubscriptionStatusProjection.Choose(coverage, now, commercial: false);
        var next = NextBoundary(coverage, now, term?.NextDeadline);
        var replacement = await ReadReplacementAsync(account, shop, request, term?.TermId, now, ct);
        if (replacement.NextStart is { } start)
        {
            next = Earlier(next, start);
        }

        if (replacement.ExceptionNext is { } exNext)
        {
            next = Earlier(next, exNext);
        }

        var nextVerification = Earlier(next, Earlier(accountHead.UpstreamVerifiedAt.AddHours(47), now.AddHours(47)));
        var revision = await NextShopRevisionAsync(account, shop, nextVerification, ct);
        var (suspension, released) = await ReadShopRestrictionsAsync(account, shop, ct);
        var closure = await ReadClosureAsync(account, shop, request, eventId, revision, ct);
        var shopHead = BuildShopHead(
            (revision, now, next),
            (term, coverage),
            (suspension, released),
            closure,
            replacement);
        var snapshot = new EntitlementSnapshotV1(
                1,
                EntitlementSnapshotsV1.PolicyVersion,
                eventId ?? Guid.NewGuid(),
                account,
                shop,
                request,
                accountHead,
                shopHead);
        await AppendAsync(snapshot, ct);
        if (!reconcile)
        {
            await BillingChangeVersions.AccountAsync(db, account, ct);
        }

        return snapshot;
    }

    private static ShopEntitlementSnapshotV1 BuildShopHead(
        (long Revision, DateTimeOffset Now, DateTimeOffset? Next) publication,
        (SubscriptionTermStatusV1? Term, ShopCoverage Coverage) access,
        (CustomerSuspensionV1? Suspension, long? Released) restrictions,
        ClosureFacts closure,
        ReplacementHead replacement)
    {
        var (revision, now, next) = publication;
        var (term, coverage) = access;
        var (suspension, released) = restrictions;
        var state = closure.Closed ? ShopClosuresV1.Closed : term?.State ?? "PendingActivation";
        var slotAssignmentId = !closure.Closed
                && term is not null
                && coverage.Term is { } baseline
                && term.TermId == baseline.TermId ? baseline.SlotAssignmentId : null;
        return new ShopEntitlementSnapshotV1(
                revision,
                now,
                state,
                term?.TermId,
                term?.Basis,
                term?.StartsAt,
                term?.AccessEndsAt,
                next,
                term?.PurchasedCapacity,
                term?.MemberAllowance,
                suspension,
                released,
                closure.OpeningCutoff,
                closure.Revision,
                slotAssignmentId,
                replacement.Incoming,
                replacement.Released,
                !closure.Closed ? replacement.ExceptionId : null,
                !closure.Closed ? replacement.ExceptionLeg : null,
                !closure.Closed ? replacement.ExceptionGeneration : null);
    }

    private async Task<(CustomerSuspensionV1? Suspension, long? Released)> ReadShopRestrictionsAsync(
        Guid account,
        Guid shop,
        CancellationToken ct)
    {
        var suspension = await (
            from persistedRow147 in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalRestrictionsView>()
            .AsNoTracking()
            where ((persistedRow147.AccountId != null
                && persistedRow147.AccountId == account)
                && (persistedRow147.ShopId != null
                && persistedRow147.ShopId == shop))
            select new CustomerSuspensionV1(
                persistedRow147.Mode!,
                (DateTimeOffset)persistedRow147.EffectiveAt!,
                persistedRow147.CustomerExplanation!))
            .SingleOrDefaultAsync(ct);
        var released = await db.SelectScalar(
                () => (
            from l in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionReleaseRecord>()
            .AsNoTracking()
            from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalRestrictionRecord>()
            .AsNoTracking()
            .Where(r => (r.Id == l.RestrictionId))
            where ((l.AccountId == account)
                && (r.ShopId != null
                && r.ShopId == shop))
            select (long?)l.PriorRevision).Max())
            .SingleAsync(ct);
        return (suspension, released);
    }

    private async Task<AccountRestrictionSnapshotV1> ReadAccountAsync(
        Guid account,
        bool reconcile,
        DateTimeOffset now,
        CancellationToken ct)
    {
        // Refresh verification without replacing the restriction set by the provider writer.
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        await db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.entitlement_account_heads (account_id, revision, upstream_verified_at, restriction)
                            VALUES ({account}, 1, {now}, 'Unrestricted')
                            ON CONFLICT (account_id) DO UPDATE SET revision = entitlement_account_heads.revision + 1,
                                upstream_verified_at = EXCLUDED.upstream_verified_at
                            WHERE {reconcile} AND entitlement_account_heads.upstream_verified_at < EXCLUDED.upstream_verified_at
                            """,
                ct);
        var row = await (
            from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.EntitlementAccountHeadRecord>()
            .AsNoTracking()
            from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Views.ActiveOperationalRestrictionsView>()
            .AsNoTracking()
            .Where(
                r => ((r.AccountId != null
                && r.AccountId == h.AccountId)
                && (r.ShopId == null))).DefaultIfEmpty()
            where (h.AccountId == account)
            select new AccountHead(
                (long)h.Revision,
                h.UpstreamVerifiedAt,
                h.Restriction,
                (long?)h.ReleasedRevision,
                (DateTimeOffset?)r.EffectiveAt,
                r.CustomerExplanation,
                (long?)h.PreviousReleaseRevision))
            .SingleAsync(ct);
        return new(
                row.Revision,
                row.UpstreamVerifiedAt,
                row.Restriction,
                row.ReleasedRevision,
                row.EffectiveAt is { } at ? new(row.Restriction, at, row.CustomerExplanation!) : null,
                row.PreviousReleaseRevision);
    }

    private async Task<long> NextShopRevisionAsync(Guid account, Guid shop, DateTimeOffset due, CancellationToken ct)
    {
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var rows = await db.Database.SqlQuery<long>($"""
            INSERT INTO public.entitlement_shop_heads (shop_id, account_id, revision, next_verification_at)
            VALUES ({shop}, {account}, 1, {due})
            ON CONFLICT (shop_id) DO UPDATE SET revision = entitlement_shop_heads.revision + 1,
                next_verification_at = EXCLUDED.next_verification_at
            WHERE entitlement_shop_heads.account_id = EXCLUDED.account_id
            RETURNING revision AS "Value"
            """).ToListAsync(ct);
        return rows.Single();
    }

    private async Task AppendAsync(EntitlementSnapshotV1 snapshot, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        await new LeasedHttpOutbox(db).AppendAsync(
                snapshot.EventId,
                snapshot.AccountId,
                snapshot.ShopId,
                "Snapshot",
                bytes,
                SignedServiceAssertion.Digest(bytes),
                EntitlementSnapshotsV1.Instant(deliveryClock),
                ct);
        {
            var statementRow = CreateEntitlementSnapshotRecordForAppend(snapshot);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }
    }

    private static DateTimeOffset? NextBoundary(ShopCoverage coverage, DateTimeOffset now, DateTimeOffset? selectedDeadline)
    {
        IEnumerable<TermFactsRow> rows = coverage.Grants ?? [];
        if (coverage.Term is { } baseline)
        {
            rows = rows.Prepend(baseline);
        }

        return rows.SelectMany(row =>
            {
                var status = SubscriptionStatusProjection.Project(row, now, commercial: false);
                return new DateTimeOffset?[] { status.StartsAt, status.PaidThrough, status.GraceEndsAt, status.NextDeadline };
            }).Append(selectedDeadline).Append(coverage.ConvertedPaidStartsAt).Where(date => date > now).Min();
    }

    private sealed record AccountHead(long Revision, DateTimeOffset UpstreamVerifiedAt, string Restriction,
        long? ReleasedRevision, DateTimeOffset? EffectiveAt, string? CustomerExplanation, long? PreviousReleaseRevision);

    private static DateTimeOffset Earlier(DateTimeOffset? first, DateTimeOffset other) =>
        first is { } value && value < other ? value : other;
}
