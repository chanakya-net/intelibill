using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Security.Cryptography;
using System.Text;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Notifications;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Notifications;

internal sealed partial class BillingContactStore(
    LicensingDbContext db,
    NotificationDestinationProtector protector) : IBillingContactStore
{
    private const string ActionApprove = "Approve";
    private const string ActionSelfConsent = "SelfConsent";
    private const string ActionStandaloneConsent = "StandaloneConsent";
    private const string ActionOwnerRevoke = "OwnerRevoke";
    private const string ActionHolderRevoke = "HolderRevoke";
    private static readonly TimeSpan ProofLifetime = TimeSpan.FromHours(24);

    public async Task<ErrorOr<BillingContactV1>> ApproveAsync(
        Guid accountId,
        Guid ownerActorId,
        ApproveBillingContactRequestV1 request,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var normalizedEmail = NotificationPlanner.NormalizeEmail(request.Email!);
        var destinationHash = NotificationDestinationProtector.HashEmail(normalizedEmail);
        var locale = LicenseNoticesV1.NormalizeLocale(request.Locale);
        var payloadHash = HashOperationPayload(
            ActionApprove,
            ownerActorId,
            (accountId, Guid.Empty, request.MerchantUserId),
            normalizedEmail,
            preferences: (null, locale),
            proofDigestHex: null);

        var replay = await CheckExistingApproveAsync(accountId, ownerActorId, request, payloadHash, ct);
        if (replay is not null)
        {
            return replay.Value;
        }

        if (await HasActiveConflictAsync(accountId, destinationHash, request.MerchantUserId, ct))
        {
            return Errors.Notifications.ContactConflict;
        }

        return await InsertApprovedContactAsync(
            accountId,
            ownerActorId,
            request,
            (normalizedEmail, destinationHash, locale),
            (payloadHash, now),
            ct);
    }

    public async Task<ErrorOr<BillingContactsPageV1>> ListAsync(Guid accountId, Guid? after, int take, CancellationToken ct)
    {
        DateTimeOffset? cursorApprovedAt = null;
        if (after is { } cursorId)
        {
            var found = await db.Set<Intelibill.Licensing.Domain.Entities.BillingNoticeContact>()
                .AsNoTracking()
                .Where(
                    persistedRow => (persistedRow.AccountId == accountId
                    && persistedRow.Id == cursorId))
                .Select(persistedRow => persistedRow.ApprovedAt)
                .ToListAsync(ct);
            if (found is not [var value])
            {
                return Errors.Notifications.InvalidCursor;
            }

            cursorApprovedAt = value;
        }

        var totalCount = await db.Set<Intelibill.Licensing.Domain.Entities.BillingNoticeContact>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.AccountId == accountId)
            .CountAsync(ct);
        var clamped = Math.Clamp(take, 1, LicenseNoticesV1.ContactPageSize);
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var rows = await db.Database.SqlQuery<ContactRow>(
                $"""
                                    SELECT id, account_id, merchant_user_id, destination_hash, destination_hint, locale,
                                        approved_at, verification_token_hash, verification_expires_at, verified_at,
                                        opted_in_at, revoked_at, revision
                                    FROM public.billing_notice_contacts
                                    WHERE account_id = {accountId}
                                      AND ({after}::uuid IS NULL OR (approved_at, id) > ({cursorApprovedAt}, {after}::uuid))
                                    ORDER BY approved_at ASC, id ASC
                                    LIMIT {clamped + 1}
                                    """)
            .ToListAsync(ct);
        var hasMore = rows.Count > clamped;
        var items = rows
            .Take(clamped)
            .Select(ToContract).ToArray();
        var nextCursor = hasMore
                && items.Length > 0 ? items[^1].ContactId : (Guid?)null;
        return new BillingContactsPageV1(LicenseNoticesV1.SchemaVersion, accountId, totalCount, items, nextCursor);
    }

    private async Task<ErrorOr<BillingContactV1>?> CheckExistingApproveAsync(
        Guid accountId,
        Guid ownerActorId,
        ApproveBillingContactRequestV1 request,
        byte[] payloadHash,
        CancellationToken ct)
    {
        var existingOp = await ReadOperationAsync(accountId, ActionApprove, request.OperationKey, ct);
        if (existingOp is null)
        {
            return null;
        }

        if (existingOp.ActorId != ownerActorId
            || !CryptographicOperations.FixedTimeEquals(existingOp.PayloadHash, payloadHash))
        {
            return Errors.Notifications.ContactOperationMismatch;
        }

        var existingContact = await ReadContactForAccountAsync(accountId, existingOp.ContactId, ct);
        return existingContact is null
            ? Errors.Notifications.ContactNotFound
            : ToContract(existingContact);
    }

    private Task<bool> HasActiveConflictAsync(
        Guid accountId,
        byte[] destinationHash,
        Guid? merchantUserId,
        CancellationToken ct) =>
        db.SelectScalar(
            () => ((
        from persistedRow179 in db.Set<Intelibill.Licensing.Domain.Entities.BillingNoticeContact>()
        .AsNoTracking()
        where (((persistedRow179.AccountId == accountId)
            && (persistedRow179.RevokedAt == null))
            && (((persistedRow179.DestinationHash == destinationHash)
            || (((merchantUserId != null)
            && (persistedRow179.MerchantUserId != null
            && persistedRow179.MerchantUserId == merchantUserId))))))
        select 1)).Any())
        .SingleAsync(ct);

    private async Task<BillingContactV1> InsertApprovedContactAsync(
        Guid accountId,
        Guid ownerActorId,
        ApproveBillingContactRequestV1 request,
        (string NormalizedEmail, byte[] DestinationHash, string Locale) destination,
        (byte[] PayloadHash, DateTimeOffset Now) approval,
        CancellationToken ct)
    {
        var (normalizedEmail, destinationHash, locale) = destination;
        var (payloadHash, now) = approval;
        var contactId = Guid.CreateVersion7(now);
        var protectedDestination = protector.ProtectContactDestination(accountId, contactId, normalizedEmail);
        var hint = NotificationPlanner.MaskEmail(normalizedEmail);
        var (proofToken, proofHash, proofExpiry) = PrepareStandaloneProof(
            accountId,
            contactId,
            request.MerchantUserId,
            destinationHash,
            now);
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_notice_contacts (
                id, account_id, merchant_user_id, destination_hash, protected_destination,
                destination_hint, locale, approved_by_actor_id, approved_at, operation_key,
                verification_token_hash, verification_expires_at, verified_at, opted_in_at,
                revoked_at, revoked_by_actor_id, revision)
            VALUES (
                {contactId}, {accountId}, {request.MerchantUserId}, {destinationHash}, {protectedDestination},
                {hint}, {locale}, {ownerActorId}, {now}, {request.OperationKey},
                {proofHash}, {proofExpiry}, NULL, NULL, NULL, NULL, 1)
            """, ct);

        await AppendEventAsync((contactId, accountId), "Approved", ownerActorId, revision: 1, now, ct);
        await RecordOperationAsync(
            accountId, (ActionApprove, request.OperationKey), (contactId, ownerActorId), payloadHash, (1, now), ct);

        if (proofToken is not null)
        {
            await EnqueueProofAsync(accountId, contactId, proofToken, now, ct);
        }

        return new BillingContactV1(
            contactId, accountId, request.MerchantUserId, hint, locale, now, null, null, null, 1, false);
    }

    private (string? Token, byte[]? Hash, DateTimeOffset? Expiry) PrepareStandaloneProof(
        Guid accountId,
        Guid contactId,
        Guid? merchantUserId,
        byte[] destinationHash,
        DateTimeOffset now)
    {
        if (merchantUserId is not null)
        {
            return (null, null, null);
        }

        var (proofToken, createdHash) = protector.CreateStandaloneProof(accountId, contactId, destinationHash);
        var expiry = now.Add(ProofLifetime);
        return (proofToken, createdHash, expiry);
    }

    private Task<int> EnqueueProofAsync(Guid accountId, Guid contactId, string token, DateTimeOffset now, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var ciphertext = protector.ProtectProof(accountId, contactId, id, token);
        // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.notification_email_deliveries
                (id, account_id, proof_contact_id, protected_proof, due_at, state, attempts, next_attempt_at)
            VALUES ({id}, {accountId}, {contactId}, {ciphertext}, {now}, 'Pending', 0, '-infinity')
            """, ct);
    }

    private Task<ContactRow?> ReadContactForAccountAsync(
        Guid accountId,
        Guid contactId,
        CancellationToken ct) =>
        db.Set<Intelibill.Licensing.Domain.Entities.BillingNoticeContact>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == accountId
            && persistedRow.Id == contactId))
        .Select(
            persistedRow => new ContactRow(
            persistedRow.Id,
            persistedRow.AccountId,
            (Guid?)persistedRow.MerchantUserId,
            persistedRow.DestinationHash,
            persistedRow.DestinationHint,
            persistedRow.Locale,
            persistedRow.ApprovedAt,
            persistedRow.VerificationTokenHash,
            (DateTimeOffset?)persistedRow.VerificationExpiresAt,
            (DateTimeOffset?)persistedRow.VerifiedAt,
            (DateTimeOffset?)persistedRow.OptedInAt,
            (DateTimeOffset?)persistedRow.RevokedAt,
            (int)persistedRow.Revision))
        .SingleOrDefaultAsync(ct);

    private Task<ContactRow?> LockContactForAccountAsync(
        Guid accountId,
        Guid contactId,
        CancellationToken ct) =>
        db.Set<Intelibill.Licensing.Domain.Entities.BillingNoticeContact>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == accountId
            && persistedRow.Id == contactId))
        .ForUpdate()
        .Select(
            persistedRow => new ContactRow(
            persistedRow.Id,
            persistedRow.AccountId,
            (Guid?)persistedRow.MerchantUserId,
            persistedRow.DestinationHash,
            persistedRow.DestinationHint,
            persistedRow.Locale,
            persistedRow.ApprovedAt,
            persistedRow.VerificationTokenHash,
            (DateTimeOffset?)persistedRow.VerificationExpiresAt,
            (DateTimeOffset?)persistedRow.VerifiedAt,
            (DateTimeOffset?)persistedRow.OptedInAt,
            (DateTimeOffset?)persistedRow.RevokedAt,
            (int)persistedRow.Revision))
        .SingleOrDefaultAsync(ct);

    private Task<OperationRow?> ReadOperationAsync(
        Guid accountId,
        string action,
        Guid operationKey,
        CancellationToken ct) =>
        db.Set<Intelibill.Licensing.Domain.Entities.BillingNoticeContactOperation>()
        .AsNoTracking()
        .Where(
            persistedRow => ((persistedRow.AccountId == accountId
            && persistedRow.Action == action)
            && persistedRow.OperationKey == operationKey))
        .Select(
            persistedRow => new OperationRow(
            persistedRow.ContactId,
            (Guid?)persistedRow.ActorId,
            persistedRow.PayloadHash,
            (int)persistedRow.ResultingRevision))
        .SingleOrDefaultAsync(ct);

    // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
    private Task<int> RecordOperationAsync(
        Guid accountId,
        (string Action, Guid OperationKey) operation,
        (Guid ContactId, Guid? ActorId) participants,
        byte[] payloadHash,
        (int ResultingRevision, DateTimeOffset RecordedAt) result,
        CancellationToken ct)
    {
        var (action, operationKey) = operation;
        var (contactId, actorId) = participants;
        var (resultingRevision, recordedAt) = result;
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_notice_contact_operations
                (account_id, action, operation_key, contact_id, actor_id, payload_hash, resulting_revision, recorded_at)
            VALUES (
                {accountId}, {action}, {operationKey}, {contactId}, {actorId},
                {payloadHash}, {resultingRevision}, {recordedAt})
            """, ct);
    }

    // Raw SQL reason: Pending EF conversion: preserve this legacy atomic write and its existing authorization and failure boundary.
    private Task<int> AppendEventAsync(
        (Guid ContactId, Guid AccountId) contact,
        string kind,
        Guid? actorId,
        int revision,
        DateTimeOffset recordedAt,
        CancellationToken ct)
    {
        var (contactId, accountId) = contact;
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_notice_contact_events
                (id, contact_id, account_id, event_kind, actor_id, revision, recorded_at)
            VALUES
                ({Guid.CreateVersion7(recordedAt)}, {contactId}, {accountId}, {kind}, {actorId}, {revision}, {recordedAt})
            """, ct);
    }

    private static byte[] HashOperationPayload(
        string action,
        Guid? actorId,
        (Guid AccountId, Guid ContactId, Guid? MerchantUserId) contact,
        string? normalizedEmail,
        (bool? OptedIn, string? NormalizedLocaleToken) preferences,
        string? proofDigestHex)
    {
        var (accountId, contactId, merchantUserId) = contact;
        var (optedIn, normalizedLocaleToken) = preferences;
        var raw = string.Join(
            '|',
            action,
            actorId?.ToString("D") ?? string.Empty,
            accountId.ToString("D"),
            contactId.ToString("D"),
            merchantUserId?.ToString("D") ?? string.Empty,
            normalizedEmail ?? string.Empty,
            optedIn is null ? string.Empty : (optedIn.Value ? "1" : "0"),
            normalizedLocaleToken ?? string.Empty,
            proofDigestHex ?? string.Empty);
        return SHA256.HashData(Encoding.UTF8.GetBytes(raw));
    }

    private static BillingContactV1 ToContract(ContactRow row) => new(
        row.Id,
        row.AccountId,
        row.MerchantUserId,
        row.DestinationHint,
        row.Locale,
        row.ApprovedAt.ToUniversalTime(),
        row.VerifiedAt?.ToUniversalTime(),
        row.OptedInAt?.ToUniversalTime(),
        row.RevokedAt?.ToUniversalTime(),
        row.Revision,
        Eligible: row.VerifiedAt is not null && row.OptedInAt is not null && row.RevokedAt is null);

    private sealed record ContactRow(
        Guid Id,
        Guid AccountId,
        Guid? MerchantUserId,
        byte[] DestinationHash,
        string DestinationHint,
        string Locale,
        DateTimeOffset ApprovedAt,
        byte[]? VerificationTokenHash,
        DateTimeOffset? VerificationExpiresAt,
        DateTimeOffset? VerifiedAt,
        DateTimeOffset? OptedInAt,
        DateTimeOffset? RevokedAt,
        int Revision);

    private sealed record OperationRow(
        Guid ContactId,
        Guid? ActorId,
        byte[] PayloadHash,
        int ResultingRevision);
}
