using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class BillingInvitationStore
{
    public async Task<ErrorOr<BillingInvitationProofV1>> ProofAsync(IBillingDelegationScope scope, Guid invitationId,
        DateTimeOffset delegationExpiry, CancellationToken ct)
    {
        var row = await AuthorizeInviteeAsync(scope, invitationId, ct);
        var now = Now();
        if (now >= delegationExpiry)
        {
            return Errors.Billing.DelegationInvalid;
        }

        if (row is null || !row.IsPendingAt(now))
        {
            return Errors.Billing.InvitationUnavailable;
        }

        var token = secrets.Read(row.AccountId, invitationId, scope.ActorId, row.SealedProof!);
        return token is null ? Errors.Billing.DelegationUnavailable : new BillingInvitationProofV1(token, row.Revision);
    }

    public async Task<ErrorOr<BillingAccountV1>> AcceptAsync(IBillingDelegationScope scope, Guid invitationId, Guid requestId,
        AcceptBillingInvitationV1 request, DateTimeOffset delegationExpiry, CancellationToken ct)
    {
        var row = await AuthorizeInviteeAsync(scope, invitationId, ct);
        if (row is null)
        {
            return Errors.Billing.InvitationUnavailable;
        }

        row = await LockPendingAsync(invitationId, scope.ActorId, ct);
        var now = Now();
        if (now >= delegationExpiry)
        {
            return Errors.Billing.DelegationInvalid;
        }

        if (row is null || !row.IsPendingAt(now) || row.Revision != request.ExpectedInvitationRevision ||
            !CryptographicOperations.FixedTimeEquals(row.ProofHash,
                BillingInvitationSecrets.Hash(row.AccountId, invitationId, scope.ActorId, request.Token)))
        {
            return Errors.Billing.InvitationUnavailable;
        }

        return await GrantManagerAsync(invitationId, row, (scope.ActorId, requestId, now), request.DisplayName, ct);
    }

    private async Task<PendingRow?> AuthorizeInviteeAsync(IBillingDelegationScope scope, Guid invitationId, CancellationToken ct)
    {
        var row = await FindPendingAsync(invitationId, scope.ActorId, ct);
        if (row is null
                || !row.IsPendingAt(Now()))
        {
            return null;
        }

        await scope.UseAccountAsync(row.AccountId, ct);
        await BillingAccountLock.TakeAsync(db, row.AccountId, ct);
        var current = await db.BillingInviterIsCurrent(invitationId)
            .AsNoTracking()
            .Select(persistedRow => (bool)persistedRow.Value!)
            .SingleAsync(ct);
        return current ? row : null;
    }

    private async Task<PendingRow?> FindPendingAsync(
        Guid invitationId,
        Guid actorId,
        CancellationToken ct) =>
        await db.Set<BillingAccountInvitationRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.Id == invitationId
            && persistedRow.InvitedActorId == actorId)
            && persistedRow.Revision == 1))
        .Select(
            persistedRow => new PendingRow(
            persistedRow.AccountId,
            (int)persistedRow.Revision,
            persistedRow.ProofHash,
            persistedRow.SealedProof,
            persistedRow.CreatedAt,
            persistedRow.ExpiresAt))
        .SingleOrDefaultAsync(ct);

    private async Task<PendingRow?> LockPendingAsync(Guid invitationId, Guid actorId, CancellationToken ct)
    {
        var rows = await db.Set<BillingAccountInvitationRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.Id == invitationId
                && persistedRow.InvitedActorId == actorId)
                && persistedRow.Revision == 1))
            .ForUpdate()
            .Select(
                persistedRow => new PendingRow(
                persistedRow.AccountId,
                (int)persistedRow.Revision,
                persistedRow.ProofHash,
                persistedRow.SealedProof,
                persistedRow.CreatedAt,
                persistedRow.ExpiresAt))
            .ToListAsync(ct);
        return rows.SingleOrDefault();
    }

    private async Task<ErrorOr<BillingAccountV1>> GrantManagerAsync(
        Guid invitationId,
        PendingRow row,
        (Guid Actor, Guid RequestId, DateTimeOffset Now) acceptance,
        string? displayName,
        CancellationToken ct)
    {
        var (actor, requestId, now) = acceptance;
        var member = Guid.CreateVersion7(now);
        var changed = await db.Set<BillingAccountInvitationRecord>()
            .Where(
                persistedRow => (persistedRow.Id == invitationId
                && persistedRow.Revision == row.Revision))
            .ExecuteUpdateAsync(
                setters => setters
            .SetProperty(persistedRow => persistedRow.Revision, 2)
            .SetProperty(persistedRow => persistedRow.AcceptedAt, now)
            .SetProperty(persistedRow => persistedRow.AcceptedMemberId, member)
            .SetProperty(persistedRow => persistedRow.SealedProof, (string?)null),
                ct);
        if (changed != 1)
        {
            return Errors.Billing.InvitationUnavailable;
        }
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var created = await ReferenceInsert.RunAsync(
                db,
                "billing_account_members",
                () => db.Database.ExecuteSqlAsync(
                $"""
                            INSERT INTO public.billing_account_members
                                (id, account_id, merchant_user_id, role, status, revision, created_at)
                            VALUES ({member}, {row.AccountId}, {actor}, 2, 1, 1, {now})
                            ON CONFLICT (account_id, merchant_user_id) WHERE status = 1 DO NOTHING
                            """,
                ct),
                ct);
        if (created != 1)
        {
            return Errors.Billing.InvitationUnavailable;
        }

        if (displayName is not null)
        {
            await SaveDisplayNameAsync(row.AccountId, member, displayName, ct);
        }

        await AuditAsync((invitationId, row.AccountId), (actor, requestId, now), "Accepted", 2, member, ct);
        await BillingChangeVersions.AccountAsync(db, row.AccountId, ct);
        await BillingChangeVersions.ActorAsync(db, actor, ct);
        var account = await accounts.FindAsync(row.AccountId, actor, ct);
        return account is null ? Errors.Billing.DelegationUnavailable : new BillingAccountV1(
                row.AccountId,
                account.Name,
                MerchantBillingDelegationV1.ManagerRole,
                account.CreatedAt,
                account.Reference);
    }

    private sealed record PendingRow(Guid AccountId, int Revision, byte[] ProofHash, string? SealedProof,
        DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt)
    {
        internal bool IsPendingAt(DateTimeOffset now) => SealedProof is not null && CreatedAt <= now && now < ExpiresAt;

        public override string ToString() => "[REDACTED]";
    }
}
