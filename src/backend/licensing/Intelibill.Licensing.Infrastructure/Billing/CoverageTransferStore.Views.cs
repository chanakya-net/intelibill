using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using static Intelibill.Shared.Contracts.V1.CoverageTransfersV1;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageTransferStore
{
    private static readonly string[] Purposes = [SourceBillingOwner, DestinationBillingOwner, ShopOwner];

    public Task<Guid?> CounterpartyAsync(Guid account, Guid transfer, CancellationToken ct) =>
        (
        from persistedRow206 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageTransferProposalRecord>()
        .AsNoTracking()
        where (persistedRow206.TransferId == transfer)
        select (Guid?)((persistedRow206.SourceAccountId == account) ? persistedRow206.DestinationAccountId : persistedRow206
            .SourceAccountId))
        .SingleOrDefaultAsync(ct);

    public async Task<ErrorOr<CoverageTransferListV1>> ListAsync(Guid account, Guid actor, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        var page = await db.Set<CoverageTransferProposalRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => new[] { persistedRow.SourceAccountId, persistedRow.DestinationAccountId }.Contains(account))
            .OrderByDescending(persistedRow => persistedRow.CreatedAt)
            .ThenBy(persistedRow => persistedRow.TransferId)
            .Take(PageSize + 1)
            .Select(row => new { row.TransferId, row.DestinationAccountId })
            .ToArrayAsync(ct);
        var items = new List<CoverageTransferV1>(PageSize);
        if (page.Length == 0)
        {
            return new CoverageTransferListV1(account, now, [], false);
        }

        var owner = await OwnerAsync(account, actor, ct);
        var ownName = page.Take(PageSize).Any(row => row.DestinationAccountId == account)
            ? await AccountNameAsync(account, ct)
            : null;
        foreach (var row in page.Take(PageSize))
        {
            var view = await ViewAsync(row.TransferId, account, actor, now, ct, (owner, ownName));
            if (!view.IsError)
            {
                items.Add(view.Value);
            }
        }

        return new CoverageTransferListV1(account, now, [.. items], page.Length > PageSize);
    }

    public Task<ErrorOr<CoverageTransferV1>> ReadAsync(Guid account, Guid actor, Guid transfer, CancellationToken ct) =>
        ViewAsync(transfer, account, actor, EntitlementSnapshotsV1.Instant(clock), ct);

    public async Task<ErrorOr<CoverageTransferOwnerTermsV1>> OwnerReadAsync(
        Guid source,
        Guid shop,
        Guid transfer,
        CancellationToken ct)
    {
        await db.SetLocalConfigAsync(LicensingSessionSetting.CoverageTransferId, transfer.ToString("D"), ct);
        var now = EntitlementSnapshotsV1.Instant(clock);
        if (await ProposalAsync(transfer, now, ct) is not { } p
                || p.SourceAccountId != source
                || p.ShopId != shop)
        {
            return Errors.Coverage.TransferNotFound;
        }

        return new CoverageTransferOwnerTermsV1(
                Project(p, await ConsentsAsync(transfer, ct), viewerAccount: null, viewer: null, null),
                p.SourceAffiliationId);
    }

    /// <summary>The narrow participant projection. The viewer must be a live Billing Owner of one of the two parties.</summary>
    private async Task<ErrorOr<CoverageTransferV1>> ViewAsync(
        Guid transfer,
        Guid account,
        Guid actor,
        DateTimeOffset now,
        CancellationToken ct,
        (LiveOwner? Owner, string? Name)? viewer = null)
    {
        if (await ProposalAsync(transfer, now, ct) is not { } p
                || (p.SourceAccountId != account
                && p.DestinationAccountId != account))
        {
            return Errors.Coverage.TransferNotFound;
        }

        var owner = viewer.HasValue ? viewer.Value.Owner : await OwnerAsync(account, actor, ct);
        string? ownName = null;
        if (account == p.DestinationAccountId)
        {
            ownName = viewer.HasValue ? viewer.Value.Name : await AccountNameAsync(account, ct);
        }

        return Project(p, await ConsentsAsync(transfer, ct), account, owner, ownName);
    }

    private Task<string?> AccountNameAsync(Guid account, CancellationToken ct) =>
        db.Set<Intelibill.Licensing.Domain.Entities.BillingAccount>()
            .AsNoTracking()
            .Where(row => row.Id == account)
            .Select(row => row.Name)
            .SingleOrDefaultAsync(ct);

    private static CoverageTransferV1 Project(Proposal p, ConsentRow[] rows, Guid? viewerAccount, LiveOwner? viewer,
        string? destinationName)
    {
        var consents = Purposes.Select(purpose => Status(purpose, rows)).ToArray();
        var collected = (p.Blocker is null || p.ApprovalState is not null) && consents.All(c => c.Status == Accepted);
        var state = p.ApprovalState ?? (p.Blocker switch
        {
            null => collected ? ConsentsCollected : AwaitingConsents,
            "Expired" => Expired,
            _ => Retired,
        });
        // The destination is named to the other parties only once its own live owner has accepted.
        destinationName ??= Current(DestinationBillingOwner, rows) is { Kind: Accepted, Current: true } accepted
            ? accepted.AccountName : null;
        string[] purposes = viewer is null ? [] : viewerAccount == p.SourceAccountId ? [SourceBillingOwner] : [DestinationBillingOwner];
        return new(p.TransferId, p.ProposalRevision, p.TermsDigest, p.SourceAccountId, p.SourceAccountName,
            p.DestinationAccountId, destinationName, p.ShopId, p.ShopName, p.Treatment, p.CutoverAt, p.SourcePaidThroughAt,
            p.ObservedPermitCount, p.ObservedPermitDeadline, true, p.CreatedAt, p.ExpiresAt, state,
            p.ApprovalState is not null
                || p.Blocker is null or "Expired" ? null : p.Blocker,
                consents,
                collected,
                collected && p.ApprovalState is null,
                purposes,
                viewer?.Revision);
    }

    /// <summary>The latest decision of a purpose. A revocation always wins its generation, whatever order rows arrived in.</summary>
    private static ConsentRow? Current(string purpose, ConsentRow[] rows) =>
        rows.Where(r => r.Purpose == purpose).OrderByDescending(r => r.Generation)
            .ThenByDescending(r => r.Kind == Revoked).FirstOrDefault();

    private static CoverageTransferConsentStatusV1 Status(string purpose, ConsentRow[] rows) => Current(purpose, rows) switch
    {
        null => new(purpose, AwaitingConsent, 0, null),
        { Kind: Revoked } r => new(purpose, Revoked, r.Generation, r.RecordedAt),
        // An accepted consent stands only while the exact authority that gave it is still the live owner.
        { } r => new(purpose, r.Current ? Accepted : Stale, r.Generation, r.RecordedAt),
    };

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private Task<Proposal?> ProposalAsync(Guid transfer, DateTimeOffset now, CancellationToken ct,
        CoverageTransferShopAuthorityV1? merchant = null) =>
        db.Database.SqlQuery<Proposal>($"""
            SELECT p.transfer_id, p.proposal_revision, p.terms_digest,
                p.source_account_id, p.source_account_name::text AS source_account_name,
                p.destination_account_id, p.source_term_id, p.shop_id, p.shop_name, p.source_affiliation_id, p.treatment,
                p.cutover_at, p.source_paid_through_at, p.observed_permit_count, p.observed_permit_deadline,
                p.created_at, p.expires_at, public.coverage_transfer_blocker(p.transfer_id, {now},
                    {merchant?.EvaluatedAt}::timestamptz, {merchant?.PermitDigest}::text) AS blocker,
                public.coverage_transfer_participant_state(p.transfer_id) AS approval_state
            FROM public.coverage_transfer_proposals p WHERE p.transfer_id = {transfer}
            """).SingleOrDefaultAsync(ct);

    private Task<ConsentRow[]> ConsentsAsync(Guid transfer, CancellationToken ct) =>
        (
        from c in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CoverageTransferConsentRecord>()
        .AsNoTracking()
        where (c.TransferId == transfer)
        select new ConsentRow(
            c.EventId,
            c.Purpose,
            (int)c.Generation,
            c.Kind,
            c.AccountId,
            c.AccountName,
            c.ActorId,
            c.MemberId,
            (long)c.AuthorityRevision,
            (Guid?)c.OperationKey,
            c.RequestHash,
            c.RecordedAt,
            // Preserve the SQL CASE so shop owners bypass the account-scoped ownership check.
            (c.Purpose == "ShopOwner" ? true : LicensingDbContext.CoverageTransferOwnerCurrentValue(
                c.AccountId,
                c.ActorId,
                c.MemberId,
                c.AuthorityRevision))!.Value))
        .ToArrayAsync(ct);

    private sealed record Proposal(Guid TransferId, long ProposalRevision, string TermsDigest, Guid SourceAccountId,
        string SourceAccountName, Guid DestinationAccountId, Guid SourceTermId, Guid ShopId, string ShopName,
        Guid SourceAffiliationId, string Treatment, DateTimeOffset? CutoverAt, DateTimeOffset SourcePaidThroughAt,
        int ObservedPermitCount, DateTimeOffset? ObservedPermitDeadline, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
        string? Blocker, string? ApprovalState);

    private sealed record ConsentRow(Guid EventId, string Purpose, int Generation, string Kind, Guid AccountId,
        string? AccountName, Guid ActorId, Guid MemberId, long AuthorityRevision, Guid? OperationKey, string? RequestHash,
        DateTimeOffset RecordedAt, bool Current);
}
