using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Security.Cryptography;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class BillingOwnershipTransferStore
{

    public async Task<ErrorOr<BillingOwnershipOutcomeV1>> AcceptAsync(
        IBillingDelegationScope scope,
        VerifiedBillingDelegation proof,
        Guid transfer,
        AcceptBillingOwnershipTransferV1 request,
        CancellationToken ct)
    {
        var proposal = await db.Set<BillingOwnershipProposalRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (persistedRow.Id == transfer
                && (persistedRow.RecipientActorId != null
                && persistedRow.RecipientActorId == scope.ActorId)))
            .Select(
                persistedRow => new ProposalScope(persistedRow.AccountId, persistedRow.ExpiresAt, persistedRow.OwnerActorId))
            .SingleOrDefaultAsync(ct);
        if (proposal is null)
        {
            return Errors.Billing.OwnershipTransferMissing;
        }

        await scope.UseAccountAsync(proposal.AccountId, ct);
        await BillingAccountLock.TakeAsync(db, proposal.AccountId, ct);
        if (Now >= proof.ExpiresAt)
        {
            return Errors.Billing.DelegationInvalid;
        }

        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { transfer, request }));
        if (await FindReceiptAsync(request.OperationKey, ct) is { } receipt)
        {
            return CryptographicOperations.FixedTimeEquals(
                receipt.RequestHash,
                hash) ? receipt.ToOutcome() : Errors.Billing.OperationPayloadMismatch;
        }

        if (request.ExpectedVersion != 1)
        {
            return Errors.Billing.OwnershipTransferConflict;
        }

        return await ChangeOwnerAsync(proof, proposal, transfer, request, hash, ct);
    }

    private async Task<ErrorOr<BillingOwnershipOutcomeV1>> ChangeOwnerAsync(
        VerifiedBillingDelegation proof,
        ProposalScope proposal,
        Guid transfer,
        AcceptBillingOwnershipTransferV1 request,
        byte[] hash,
        CancellationToken ct)
    {
        var now = Now;
        var memberId = Guid.CreateVersion7(now);
        var committed = await ReferenceInsert.RunAsync(
                db,
                "billing_account_members",
                () => db.AcceptBillingOwnershipTransfer(
                transfer,
                memberId,
                request.OperationKey,
                proof.RequestId,
                hash,
                request.ResponsibilityPolicyVersion,
                now)
            .AsNoTracking()
            .Select(persistedRow => (bool)persistedRow.Value!)
            .SingleAsync(ct),
                ct);
        if (Now >= proof.ExpiresAt)
        {
            return Errors.Billing.DelegationInvalid;
        }

        if (!committed
                || Now >= proposal.ExpiresAt)
        {
            return Errors.Billing.OwnershipTransferConflict;
        }

        await BillingChangeVersions.AccountAsync(db, proposal.AccountId, ct);
        await BillingChangeVersions.ActorAsync(db, proposal.OwnerActorId, ct);
        await BillingChangeVersions.ActorAsync(db, proof.ActorId, ct);
        return new BillingOwnershipOutcomeV1(
                request.OperationKey,
                proposal.AccountId,
                transfer,
                now,
                MerchantBillingDelegationV1.OwnerRole);
    }

    public async Task<ErrorOr<BillingOwnershipOutcomeV1>> RecoverAcceptAsync(Guid key, CancellationToken ct) =>
        await FindReceiptAsync(key, ct) is { } receipt ? receipt.ToOutcome() : Errors.Billing.OwnershipTransferMissing;

    private Task<AcceptanceReceipt?> FindReceiptAsync(
        Guid key,
        CancellationToken ct) =>
        db.Set<BillingOwnershipAcceptanceRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.OperationKey == key)
        .Select(
            persistedRow => new AcceptanceReceipt(
            persistedRow.OperationKey,
            persistedRow.AccountId,
            persistedRow.TransferId,
            persistedRow.EffectiveAt,
            persistedRow.RequestHash))
        .SingleOrDefaultAsync(ct);

    private sealed record ProposalScope(Guid AccountId, DateTimeOffset ExpiresAt, Guid OwnerActorId);

    private sealed record AcceptanceReceipt(Guid OperationKey, Guid AccountId, Guid TransferId, DateTimeOffset EffectiveAt,
        byte[] RequestHash)
    {
        internal BillingOwnershipOutcomeV1 ToOutcome() =>
            new(OperationKey, AccountId, TransferId, EffectiveAt, MerchantBillingDelegationV1.OwnerRole);
    }
}
