using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Persistence;
using System.Security.Cryptography;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Licensing.Infrastructure.AdminIdentities;
using Intelibill.Licensing.Infrastructure.Billing;
using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data;
using Npgsql;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{

    private async Task<AdminIdentity?> LockManualAdminAsync(AdminSessionCaller caller, CancellationToken ct)
    {
        return (await db.Set<AdminIdentity>()
            .Where(row => row.Id == caller.AdminId)
            .ForShare()
            .AsNoTracking()
            .ToListAsync(ct)).SingleOrDefault();
    }

    public async Task<ErrorOr<T>> InManualScopeAsync<T>(
        AdminSessionCaller caller,
        (Guid Account, Guid Order) target,
        bool recentMfa,
        bool lockAccount,
        Func<DateTimeOffset, CancellationToken, Task<ErrorOr<T>>> operation,
        CancellationToken ct)
    {
        var (account, order) = target;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.SetLockTimeoutAsync(LockWait.Brief, ct);
            var actor = await LockManualAdminAsync(caller, ct);
            var session = await AdminAuthorityLocks.LockSessionAsync(db, caller, ct);
            if (ManualAuthority(caller, actor, session, recentMfa) is { } denied)
            {
                return denied;
            }

            await db.SetLocalConfigsAsync(
                    [
                    (LicensingSessionSetting.BillingAccountId, account.ToString("D")),
                    (LicensingSessionSetting.ManualAdminId, caller.AdminId.ToString("D")),
                    (LicensingSessionSetting.ManualSessionId, caller.SessionId.ToString("D")),
                    (LicensingSessionSetting.ManualOrderId, order.ToString("D"))],
                    ct);
            if (lockAccount)
            {
                await BillingAccountLock.TakeAsync(db, account, ct);
            }

            if (ManualAuthority(caller, actor, session, recentMfa) is { } expired)
            {
                return expired;
            }

            var result = await operation(session!.MfaVerifiedAt, ct);
            if (result.IsError)
            {
                return result;
            }

            if (ManualAuthority(caller, actor, session, recentMfa) is { } lost)
            {
                return lost;
            }

            await transaction.CommitAsync(ct);
            return result;
        }
        catch (PostgresException error) when (error.ConstraintName == "manual_receiving_reference")
        {
            return Errors.ManualPayment.ReferenceConflict;
        }
        catch (Exception error) when (SqlState(error) is PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected)
        {
            return Errors.Billing.PaymentStorageBusy;
        }
        catch (Exception error) when (error is NpgsqlException
            or TimeoutException
            or CryptographicException
            or DbUpdateException { InnerException: NpgsqlException })
        {
            ct.ThrowIfCancellationRequested();
            LogUnavailable(logger, SqlState(error) ?? error.GetType().Name);
            return Errors.ManualPayment.Unavailable;
        }
    }

    private Error? ManualAuthority(AdminSessionCaller caller, AdminIdentity? actor, AdminSession? session, bool recentMfa)
    {
        var now = sessionClock.GetUtcNow();
        if (session is null || now >= caller.AccessExpiresAt || !session.IsLiveAt(now)
            || actor is not { DeactivatedAt: null, MfaEnrolledAt: not null })
        {
            return Errors.Admin.SessionEnded;
        }

        if (!actor.Capabilities.HasFlag(AdminCapability.Billing))
        {
            return Errors.ManualPayment.AccessDenied;
        }

        if (recentMfa && !new ProviderActor(caller.AdminId, session.MfaVerifiedAt).HasRecentMfa(now))
        {
            return Errors.ManualPayment.RecentMfaRequired;
        }

        return null;
    }

    public Task<DateTimeOffset?> ManualVerifiedAtAsync(Guid account, Guid order, CancellationToken ct) =>
        db.SelectScalar(
            () => (
        from persistedRow72 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ManualPaymentReceiptRecord>()
        .AsNoTracking()
        where ((persistedRow72.AccountId == account)
            && (persistedRow72.OrderId == order))
        select (DateTimeOffset?)persistedRow72.VerifiedAt).Min())
        .SingleAsync(ct);

    public Task<bool> OnlineFundsNeedReviewAsync(Guid account, Guid order, CancellationToken ct) =>
        db.SelectScalar(
            () => ((
        from e in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentEventRecord>()
        .AsNoTracking()
        where ((((e.AccountId == account)
            && (e.OrderId == order))
            && (e.Kind == PaymentEventKinds.PaidNeedsReview))
            && !((
            from h in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentRestorationHoldRecord>()
        .AsNoTracking()
            from f in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentFulfilmentRecord>()
        .AsNoTracking()
        .Where(f => (h.AccountId == f.AccountId)
            && (h.OrderId == f.OrderId))
            where ((((h.AccountId == e.AccountId)
            && (h.OrderId == e.OrderId))
            && (h.AttemptId != null
            && h.AttemptId == e.AttemptId))
            && (f.AttemptId != null
            && f.AttemptId == e.AttemptId))
            select 1)).Any())
        select 1)).Any())
        .SingleAsync(ct);

    public async Task<StoredManualReceipt?> FindManualAsync(Guid account, Guid key, bool byOperation, CancellationToken ct)
    {
        var rows = ManualReceiptRows(account, includeEvidence: true);
        var row = await (byOperation ? rows.Where(r => r.OperationKey == key) : rows.Where(r => r.ReceiptId == key))
            .SingleOrDefaultAsync(ct);
        return row is null ? null : new(row.OrderId, row.ToReceipt(), row.ProtectedPayload);
    }

    public async Task<IReadOnlyList<ManualPaymentReceipt>> ListManualAsync(Guid account, Guid order, CancellationToken ct)
    {
        var rows = await ManualReceiptRows(account, includeEvidence: false).Where(r => r.OrderId == order)
            .OrderByDescending(r => r.VerifiedAt).ThenBy(r => r.ReceiptId).Take(40).ToListAsync(ct);
        return rows.Select(row => row.ToReceipt()).ToArray();
    }

    private IQueryable<ManualReceiptRow> ManualReceiptRows(Guid account, bool includeEvidence) =>
        (
        from r in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ManualPaymentReceiptRecord>()
        .AsNoTracking()
        from i in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.CapacityIncreaseRecord>()
        .AsNoTracking()
        .Where(
            i => (((i.AccountId == r.AccountId)
            && (i.OrderId == r.OrderId))
            && (i.ReceiptId != null
            && i.ReceiptId == r.ReceiptId))).DefaultIfEmpty()
        from sr in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.ScheduledCapacityReductionRecord>()
        .AsNoTracking()
        .Where(
            sr => (((sr.AccountId == r.AccountId)
            && (sr.OrderId != null
            && sr.OrderId == r.OrderId))
            && (sr.ReceiptId != null
            && sr.ReceiptId == r.ReceiptId))).DefaultIfEmpty()
        where (r.AccountId == account)
        select new ManualReceiptRow
        {

            ReceiptId = r.ReceiptId,
            OrderId = r.OrderId,
            OperationKey = r.OperationKey,
            AdminId = r.AdminId,
            MfaVerifiedAt = r.MfaVerifiedAt,
            ReceivedAt = r.ReceivedAt,
            VerifiedAt = r.VerifiedAt,
            AmountPaise = (long)r.AmountPaise,
            Currency = r.Currency,
            ReceivingAccountId = r.ReceivingAccountId,
            ConfigurationVersion = r.ConfigurationVersion,
            EvidencePolicyVersion = r.EvidencePolicyVersion,
            Environment = r.Environment,
            ReviewReason = (((i.State == "Applied")
            || (sr.State == "Applied")) ? null : (i.State == "NeedsReview") ? i.Reason : (sr.State == "NeedsResolution"
            || sr.State == "NeedsReview") ? sr.Reason : r.ReviewReason),
            TermId = (Guid?)((i.State == "Applied") ? i.TermId : (sr.State == "Applied") ? sr.SuccessorTermId : r.TermId),
            ProtectedPayload = (includeEvidence ? r.ProtectedPayload : ""),
            BusinessReference = r.BusinessReference

        }

    );

    public Task UseManualReceiptAsync(
        Guid receipt,
        CancellationToken ct) =>
        db.SetLocalConfigAsync(LicensingSessionSetting.ManualReceiptId, receipt.ToString("D"), ct);

    public async Task SaveManualAsync(
        (Guid Account, Guid Order) target,
        AdminSessionCaller caller,
        ConfirmManualPayment command,
        ManualPaymentReceipt receipt,
        (string Digest, string ProtectedPayload) evidence,
        CancellationToken ct)
    {
        var (account, order) = target;
        var (digest, protectedPayload) = evidence;
        await UseManualReceiptAsync(receipt.ReceiptId, ct);
        await ReferenceInsert.RunAsync(
                db,
                "manual_payment_receipts",
                async () =>
        {
            var statementRow = CreateManualPaymentReceiptRecordForSaveManual(
                receipt,
                (account, order),
                caller,
                protectedPayload,
                digest,
                command);
            await using var statementWrite = await db.CreateStatementWriteAsync(ct);
            statementWrite.Add(statementRow);
            return await statementWrite.SaveChangesAsync(ct);
        },
                ct);
    }

    private sealed record ManualReceiptRow
    {
        public Guid ReceiptId { get; init; }
        public Guid OrderId { get; init; }
        public Guid OperationKey { get; init; }
        public Guid AdminId { get; init; }
        public DateTimeOffset MfaVerifiedAt { get; init; }
        public DateTimeOffset ReceivedAt { get; init; }
        public DateTimeOffset VerifiedAt { get; init; }
        public long AmountPaise { get; init; }
        public string Currency { get; init; } = null!;
        public string ReceivingAccountId { get; init; } = null!;
        public string ConfigurationVersion { get; init; } = null!;
        public string EvidencePolicyVersion { get; init; } = null!;
        public string Environment { get; init; } = null!;
        public string? ReviewReason { get; init; }
        public Guid? TermId { get; init; }
        public string ProtectedPayload { get; init; } = null!;
        public string BusinessReference { get; init; } = null!;

        internal ManualPaymentReceipt ToReceipt() =>
        new(
                ReceiptId,
                OperationKey,
                AdminId,
                MfaVerifiedAt.ToUniversalTime(),
                ReceivedAt.ToUniversalTime(),
                VerifiedAt.ToUniversalTime(),
                AmountPaise,
                Currency,
                ReceivingAccountId,
                ConfigurationVersion,
                EvidencePolicyVersion,
                Environment,
                ReviewReason,
                TermId)
        {

            Reference = BusinessReference

        };
    }
}
