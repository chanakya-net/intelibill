using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class BillingOwnershipTransferStore(LicensingDbContext db, TimeProvider clock)
    : IBillingOwnershipTransferStore
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private DateTimeOffset Now => BillingAccountRules.StorageInstant(clock.GetUtcNow());

    public async Task<ErrorOr<BillingOwnershipAcknowledgementV1>> IssueAsync(
        VerifiedBillingDelegation proof,
        Guid account,
        IssueBillingOwnershipTransferV1 request,
        CancellationToken ct)
    {
        var now = Now;
        var transfer = Guid.CreateVersion7(now);
        var hash = Convert.FromHexString(request.RequestSha256);
        var saved = await db.IssueBillingOwnershipTransfer(
                transfer,
                request.RecipientActorId,
                request.ExpectedVersion,
                request.OperationKey,
                proof.RequestId,
                hash,
                request.Reason,
                BillingOwnershipTransfersV1.Policy,
                now,
                now + Lifetime)
            .AsNoTracking()
            .Select(persistedRow => (bool)persistedRow.Value!)
            .SingleAsync(ct);
        if (Now >= proof.ExpiresAt)
        {
            return Errors.Billing.DelegationInvalid;
        }

        if (!saved)
        {
            return Errors.Billing.OwnershipTransferConflict;
        }

        var previous = await db.Set<BillingOwnershipProposalRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.OwnerActorId == proof.ActorId)
                && persistedRow.OperationKey == request.OperationKey))
            .Select(persistedRow => persistedRow.RequestHash)
            .SingleOrDefaultAsync(ct);
        if (previous is null
                || !CryptographicOperations.FixedTimeEquals(previous, hash))
        {
            return Errors.Billing.OperationPayloadMismatch;
        }

        await SaveSenderLabelAsync(transfer, ct);
        var recipient = await db.Set<BillingOwnershipProposalRecord>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.Id == transfer)
            .Select(persistedRow => (Guid?)persistedRow.RecipientActorId)
            .SingleOrDefaultAsync(ct);
        if (recipient is { } actor)
        {
            await BillingChangeVersions.ActorAsync(db, actor, ct);
        }

        return new BillingOwnershipAcknowledgementV1(request.OperationKey);
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
    private Task<int> SaveSenderLabelAsync(Guid transfer, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_ownership_proposal_labels (transfer_id, owner_reference, owner_display_name)
            SELECT p.id, m.business_reference, n.display_name
            FROM public.billing_ownership_proposals p
            JOIN public.billing_account_members m ON m.id = p.owner_member_id AND m.account_id = p.account_id
            LEFT JOIN public.billing_member_display_names n ON n.member_id = m.id AND n.account_id = m.account_id
            WHERE p.id = {transfer} AND p.recipient_actor_id IS NOT NULL
                AND EXISTS (SELECT FROM public.billing_member_descriptors({Guid.Empty}, p.recipient_actor_id))
            """, ct);

    public async Task<BillingOwnershipInboxV1> InboxAsync(Guid? after, CancellationToken ct)
    {
        var rows = await Proposals(Now).Where(row => row.TransferId.CompareTo(after ?? Guid.Empty) > 0)
            .OrderBy(row => row.TransferId).Take(BillingOwnershipTransfersV1.PageSize + 1).ToListAsync(ct);
        var items = rows.Take(BillingOwnershipTransfersV1.PageSize).ToArray();
        return new(items, rows.Count > items.Length ? items[^1].TransferId : null);
    }

    public async Task<ErrorOr<BillingOwnershipProposalV1>> PreviewAsync(Guid transfer, CancellationToken ct) =>
        await Proposals(Now).SingleOrDefaultAsync(row => row.TransferId == transfer, ct) is { } row
            ? row : Errors.Billing.OwnershipTransferMissing;

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private IQueryable<BillingOwnershipProposalV1> Proposals(DateTimeOffset now) =>
        db.Database.SqlQuery<BillingOwnershipProposalV1>($"""
            SELECT p.id AS transfer_id, p.account_id, p.account_name, p.owner_actor_id, p.recipient_actor_id,
                   1 AS revision, p.responsibility_policy_version, p.expires_at, l.owner_reference, l.owner_display_name
            FROM public.billing_ownership_proposals p
            LEFT JOIN public.billing_ownership_proposal_labels l ON l.transfer_id = p.id
            WHERE recipient_actor_id = nullif(current_setting('app.billing_actor_id', true), '')::uuid
                AND created_at <= {now} AND {now} < expires_at
                AND NOT EXISTS (SELECT FROM public.billing_ownership_acceptances a WHERE a.transfer_id = p.id)
            """);

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    public async Task<ErrorOr<BillingOwnershipAcknowledgementV1>> RecoverIssueAsync(Guid key, CancellationToken ct) =>
        await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT FROM public.billing_ownership_proposals
                WHERE owner_actor_id = nullif(current_setting('app.billing_actor_id', true), '')::uuid
                  AND operation_key = {key}) AS "Value"
            """).SingleAsync(ct) ? new BillingOwnershipAcknowledgementV1(key) : Errors.Billing.OwnershipTransferMissing;

}
