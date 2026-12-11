using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Security.Cryptography;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed class BillingMemberRemovalStore(LicensingDbContext db, TimeProvider clock) : IBillingMemberRemovalStore
{
    public async Task<ErrorOr<BillingManagerRemovalV1>> RemoveAsync(BillingMemberRemoval command, CancellationToken ct)
    {
        var target = await LockTargetAsync(command, ct);
        if (clock.GetUtcNow() >= command.ExpiresAt)
        {
            return Errors.Billing.DelegationInvalid;
        }

        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            command.MemberId,
            command.ExpectedVersion,
            command.Reason,
        }));
        var previous = await FindReceiptAsync(command, ct);
        var now = BillingAccountRules.StorageInstant(clock.GetUtcNow());
        if (clock.GetUtcNow() >= command.ExpiresAt)
        {
            return Errors.Billing.DelegationInvalid;
        }

        if (previous is not null)
        {
            return CryptographicOperations.FixedTimeEquals(previous.RequestHash, hash)
                ? Answer(command, previous.AfterRevision, previous.RemovedAt) : Errors.Billing.OperationPayloadMismatch;
        }

        if (target is null)
        {
            return Errors.Billing.MemberUnavailable;
        }

        if (target.Role == (int)BillingAccountRole.Owner)
        {
            return Errors.Billing.OwnerRemovalForbidden;
        }

        if (target.Status != (int)BillingAccountMemberStatus.Active || target.Revision != command.ExpectedVersion)
        {
            return Errors.Billing.MemberVersionConflict;
        }

        return await ApplyAsync(command, hash, now, ct);
    }

    private Task<TargetRow?> LockTargetAsync(
        BillingMemberRemoval command,
        CancellationToken ct) =>
        db.LockBillingRemovalTarget(command.MemberId)
        .AsNoTracking()
        .Select(
            persistedRow => new TargetRow(
            (int)persistedRow.Role!,
            (int)persistedRow.Status!,
            (int)persistedRow.Revision!))
        .SingleOrDefaultAsync(ct);

    private Task<ReceiptRow?> FindReceiptAsync(
        BillingMemberRemoval command,
        CancellationToken ct) =>
        db.Set<BillingMemberRemovalRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == command.AccountId
            && persistedRow.ActorId == command.ActorId)
            && persistedRow.OperationKey == command.OperationKey))
        .Select(
            persistedRow => new ReceiptRow(
            persistedRow.RequestHash,
            (int)persistedRow.AfterRevision,
            persistedRow.RemovedAt))
        .SingleOrDefaultAsync(ct);

    private async Task<ErrorOr<BillingManagerRemovalV1>> ApplyAsync(
        BillingMemberRemoval command,
        byte[] hash,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var applied = await db.RemoveBillingManager(
                command.MemberId,
                command.ExpectedVersion,
                command.OperationKey,
                command.RequestId,
                hash,
                command.Reason,
                now)
            .AsNoTracking()
            .Select(persistedRow => (bool)persistedRow.Value!)
            .SingleAsync(ct);
        if (!applied)
        {
            return Errors.Billing.MemberVersionConflict;
        }

        var removedActor = await db.BillingRemovedMemberActor(command.OperationKey)
            .AsNoTracking()
            .Select(persistedRow => (Guid?)persistedRow.Value)
            .SingleAsync(ct);
        if (removedActor is not { } actor)
        {
            return Errors.Billing.DelegationUnavailable;
        }

        await BillingChangeVersions.AccountAsync(db, command.AccountId, ct);
        await BillingChangeVersions.ActorAsync(db, actor, ct);
        return Answer(command, command.ExpectedVersion + 1, now);
    }

    private static BillingManagerRemovalV1 Answer(BillingMemberRemoval command, int revision, DateTimeOffset at) =>
        new(command.AccountId, command.MemberId, command.OperationKey, "Removed", revision, at);

    private sealed record TargetRow(int Role, int Status, int Revision);
    private sealed record ReceiptRow(byte[] RequestHash, int AfterRevision, DateTimeOffset RemovedAt);
}
