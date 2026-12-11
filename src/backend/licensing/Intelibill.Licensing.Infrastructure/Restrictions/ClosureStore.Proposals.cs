using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Text.Json;
using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{
    public Task<bool> AccountClosedAsync(Guid account, CancellationToken ct) => AccountClosedAsync(db, account, ct);

    internal static Task<bool> AccountClosedAsync(
        Data.LicensingDbContext context,
        Guid account,
        CancellationToken ct) =>
        context.Set<OperationalClosureRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.ShopId == null))
        .AnyAsync(ct);

    public async Task<int?> BillingOwnerRevisionAsync(Guid account, Guid actor, CancellationToken ct)
    {
        var rows = await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
            .AsNoTracking()
            .Where(
                persistedRow => (((persistedRow.AccountId == account
                && persistedRow.MerchantUserId == actor)
                && persistedRow.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)((int)BillingAccountRole.Owner))
                && persistedRow.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)((int)BillingAccountMemberStatus
                    .Active)))
            .ForShare()
            .Select(persistedRow => (int)persistedRow.Revision)
            .ToListAsync(ct);
        return rows is [var revision] ? revision : null;
    }

    public Task<SavedClosureProposal?> ProposalAsync(Guid account, Guid? id, DateTimeOffset now, CancellationToken ct) =>
        ReadProposalAsync(ProposalRows(account).Where(row => id == null ? row.ExpiresAt > now : row.Id == id)
            .OrderByDescending(row => row.Ordinal), ct);

    public Task<SavedClosureProposal?> ProposalByOperationAsync(Guid account, Guid operation, CancellationToken ct) =>
        ReadProposalAsync(ProposalRows(account).Where(row => row.OperationKey == operation), ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private IQueryable<ProposalRow> ProposalRows(Guid account) => db.Database.SqlQuery<ProposalRow>($"""
        SELECT id, ordinal, account_id, coalesce(operation_key, id) AS operation_key,
            actor_id, billing_revision, scope_digest, scope::text, recorded_at, expires_at
        FROM public.operational_closure_proposals WHERE account_id = {account}
        """);

    private static async Task<SavedClosureProposal?> ReadProposalAsync(IQueryable<ProposalRow> query, CancellationToken ct)
    {
        var row = await query.FirstOrDefaultAsync(ct);
        return row is null ? null : new(row.Id, row.AccountId, row.OperationKey, row.ActorId, row.BillingRevision, row.ScopeDigest,
            JsonSerializer.Deserialize<ClosureTargetV1[]>(row.Scope, EntitlementSnapshotsV1.Json)!, row.RecordedAt, row.ExpiresAt);
    }

    public async Task InsertProposalAsync(SavedClosureProposal item, CancellationToken ct)
    {
        var statementRow = CreateOperationalClosureProposalRecordForInsertProposal(item);
        await using var statementWrite = await db.CreateStatementWriteAsync(ct);
        statementWrite.Add(statementRow);
        await statementWrite.SaveChangesAsync(ct);
    }

    public Task<Guid[]> ReadNoticesAsync(Guid account, Guid proposal, CancellationToken ct) =>
        (
        from persistedRow119 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.OperationalClosureConsentNoticeRecord>()
        .AsNoTracking()
        where ((persistedRow119.AccountId == account)
            && (persistedRow119.ProposalId == proposal))
        select persistedRow119.ShopId).Distinct()
        .ToArrayAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public Task<bool> FindConsentOutcomeAsync(OwnerClosureNoticeV1 notice, Guid shop, Guid actor, Guid operation, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            WITH notices AS (
                SELECT actor_id, operation_key FROM public.operational_closure_consent_notices
                WHERE account_id = {notice.AccountId} AND proposal_id = {notice.ProposalId} AND shop_id = {shop}
            ), finalized_target AS (
                SELECT t.consent_id FROM public.operational_closure_targets t
                JOIN public.operational_closures c ON c.id = t.closure_id AND c.account_id = t.account_id
                WHERE c.shop_id IS NULL AND t.account_id = {notice.AccountId} AND t.shop_id = {shop}
                    AND t.affiliation_request_id = {notice.AffiliationRequestId}
            )
            SELECT EXISTS (SELECT FROM notices WHERE actor_id = {actor} AND operation_key = {operation})
                OR EXISTS (SELECT FROM finalized_target WHERE consent_id = {notice.ConsentId}) AS "Value"
            """).SingleAsync(ct);

    // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
    public Task RecordNoticeAsync(Guid account, Guid proposal, Guid shop, Guid actor, Guid operation, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.operational_closure_consent_notices (proposal_id, account_id, shop_id, actor_id, operation_key)
            VALUES ({proposal}, {account}, {shop}, {actor}, {operation}) ON CONFLICT DO NOTHING
            """, ct);

    private sealed record ProposalRow(Guid Id, long Ordinal, Guid AccountId, Guid OperationKey, Guid ActorId, int BillingRevision,
        string ScopeDigest, string Scope, DateTimeOffset RecordedAt, DateTimeOffset ExpiresAt);
}
