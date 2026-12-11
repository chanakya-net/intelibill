using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class BillingInvitationStore(LicensingDbContext db, BillingInvitationSecrets secrets,
    IBillingAccountStore accounts, TimeProvider clock)
    : IBillingInvitationStore
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public async Task<int> OwnerRevisionAsync(
        Guid accountId,
        Guid actorId,
        CancellationToken ct) =>
        await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccountMember>()
        .AsNoTracking()
        .Where(
            persistedRow => (((persistedRow.AccountId == accountId
            && persistedRow.MerchantUserId == actorId)
            && persistedRow.Role == (Intelibill.Licensing.Domain.Entities.BillingAccountRole)(1))
            && persistedRow.Status == (Intelibill.Licensing.Domain.Entities.BillingAccountMemberStatus)(1)))
        .Select(persistedRow => (int)persistedRow.Revision)
        .SingleOrDefaultAsync(ct);

    public async Task<ErrorOr<BillingInvitationAcknowledgementV1>> IssueAsync(
        BillingInvitationIssue command,
        CancellationToken ct)
    {
        var (account, actor, requestId, request, expiry) = command;
        var now = Now();
        if (now >= expiry)
        {
            return Errors.Billing.DelegationInvalid;
        }

        if (await OwnerRevisionAsync(account, actor, ct) != request.OwnerRevision)
        {
            return Errors.Billing.InvitationRevisionConflict;
        }

        var hash = Convert.FromHexString(request.RequestSha256);
        var previous = await db.Set<BillingInvitationIssueReceiptRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.ActorId == actor)
                && persistedRow.OperationKey == request.OperationKey))
            .Select(persistedRow => persistedRow.RequestHash)
            .SingleOrDefaultAsync(ct);
        var acknowledgement = new BillingInvitationAcknowledgementV1(request.OperationKey);
        if (previous is not null)
        {
            return CryptographicOperations.FixedTimeEquals(previous, hash) ? acknowledgement : Errors.Billing.OperationPayloadMismatch;
        }

        {
            var statementRow = CreateBillingInvitationIssueReceiptRecordForIssue(account, actor, request, hash);
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        if (request.InvitedActorId is { } recipient
                && recipient != actor
                && await CanInviteAsync(account, actor, request.OwnerRevision, recipient, now, ct))
        {
            await InsertInvitationAsync(account, (actor, requestId, request.OwnerRevision), recipient, now, ct);
        }

        return acknowledgement;
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
    private async Task<bool> CanInviteAsync(Guid account, Guid actor, int ownerRevision, Guid recipient,
        DateTimeOffset now, CancellationToken ct) => await db.Database.SqlQuery<bool>($"""
        SELECT
            NOT EXISTS (SELECT FROM public.billing_roster({Guid.Empty}, {recipient}))
            AND NOT EXISTS (
                SELECT FROM public.billing_account_invitations
                WHERE account_id = {account} AND invited_actor_id = {recipient} AND issuer_actor_id = {actor}
                  AND issuer_revision = {ownerRevision} AND revision = 1 AND expires_at > {now}
            ) AS "Value"
        """).SingleAsync(ct);

    private async Task InsertInvitationAsync(
        Guid account,
        (Guid Actor, Guid RequestId, int OwnerRevision) issuance,
        Guid recipient,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var (actor, requestId, ownerRevision) = issuance;
        var id = Guid.CreateVersion7(now);
        var (hash, sealedProof) = secrets.Create(account, id, recipient);
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_account_invitations
                (id, account_id, invited_actor_id, issuer_actor_id, issuer_revision, account_name,
                    proof_hash, sealed_proof, created_at, expires_at)
            SELECT {id}, id, {recipient}, {actor}, {ownerRevision}, name, {hash}, {sealedProof}, {now}, {now + Lifetime}
            FROM public.billing_accounts WHERE id = {account}
            """, ct);
        await AuditAsync((id, account), (actor, requestId, now), "Issued", 1, null, ct);
        await BillingChangeVersions.ActorAsync(db, recipient, ct);
    }

    public async Task<BillingInvitationInboxV1> InboxAsync(Guid? after, CancellationToken ct)
    {
        var now = Now();
        var rows = await db.Set<BillingAccountInvitationRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((persistedRow.Revision == 1
                && persistedRow.CreatedAt <= now)
                && persistedRow.ExpiresAt > now)
                && persistedRow.Id.CompareTo(after ?? Guid.Empty) > 0))
            .OrderBy(persistedRow => persistedRow.Id)
            .Take(BillingInvitationsV1.PageSize + 1)
            .Select(
                persistedRow => new BillingInvitationV1(
                persistedRow.Id,
                persistedRow.AccountId,
                persistedRow.AccountName,
                (int)persistedRow.Revision,
                persistedRow.ExpiresAt))
            .ToListAsync(ct);
        var items = rows
            .Take(BillingInvitationsV1.PageSize).ToArray();
        return new(items, rows.Count > items.Length ? items[^1].InvitationId : null);
    }

    public async Task<BillingRosterV1> RosterAsync(Guid accountId, Guid actorId, Guid? after, CancellationToken ct)
    {
        var rows = await db.BillingMemberDescriptors(after ?? Guid.Empty, null)
            .AsNoTracking()
            .OrderBy(persistedRow => persistedRow.MemberId)
            .Select(
                persistedRow => new RosterRow(
                (Guid)persistedRow.MemberId!,
                (int)persistedRow.Role!,
                (int)persistedRow.Revision!,
                (bool)persistedRow.IsCurrent!,
                persistedRow.Reference!,
                persistedRow.DisplayName))
            .ToListAsync(ct);
        var items = rows
            .Take(BillingInvitationsV1.PageSize)
            .Select(row => row.ToContract()).ToArray();
        var revision = await OwnerRevisionAsync(accountId, actorId, ct);
        var name = await db.Set<Intelibill.Licensing.Domain.Entities.BillingAccount>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.Id == accountId)
            .Select(persistedRow => persistedRow.Name)
            .SingleAsync(ct);
        return new(
                name,
                items,
                rows.Count > items.Length ? items[^1].MemberId : null,
                revision == 0 ? null : revision);
    }

    private async Task<int> AuditAsync(
        (Guid Invitation, Guid Account) subject,
        (Guid Actor, Guid RequestId, DateTimeOffset At) operation,
        string action,
        int revision,
        Guid? member,
        CancellationToken ct)
    {
        var (invitation, account) = subject;
        var (actor, requestId, at) = operation;
        var statementRow = CreateBillingInvitationAuditRecordForAudit(
            invitation,
            account,
            (actor, requestId, at),
            action,
            revision,
            member);
        await using var statementWrite = await db.CreateStatementWriteAsync(ct);
        statementWrite.Add(statementRow);
        return await statementWrite.SaveChangesAsync(ct);
    }

    private DateTimeOffset Now() => BillingAccountRules.StorageInstant(clock.GetUtcNow());
    private sealed record RosterRow(Guid MemberId, int Role, int Revision, bool IsCurrent, string Reference, string? DisplayName)
    {
        internal BillingMemberV1 ToContract() => new(
            MemberId, BillingAccountRules.RoleName((Domain.Entities.BillingAccountRole)Role), Revision, IsCurrent, Reference, DisplayName);
    }
}
