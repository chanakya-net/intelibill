using Intelibill.Shared.Web.Persistence;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{
    public Task<ErrorOr<T>> InReviewScopeAsync<T>(AdminSessionCaller caller, Guid account, bool write,
        Func<DateTimeOffset, CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken ct) =>
        InManualScopeAsync(caller, (account, Guid.Empty), true, write, operation, ct);

    public Task<UnmatchedPayment?> FindCaseAsync(Guid account, Guid id, CancellationToken ct) =>
        ReviewCases(account).SingleOrDefaultAsync(row => row.CaseId == id, ct);

    public async Task<PaymentReviewDecision?> FindDecisionAsync(Guid account, Guid key, bool byOperation, CancellationToken ct)
    {
        var row = await FindReviewDecisionRowAsync(account, key, byOperation, ct);
        if (row is null)
        {
            return null;
        }

        var command = JsonSerializer.Deserialize<ReviewPaymentCommand>(
            ReviewProtector(account, row.CaseId, row.OperationKey).Unprotect(row.ProtectedPayload))
            ?? throw new CryptographicException("Payment review evidence cannot be read.");
        return new(row.CaseId, row.OperationKey, 1, command.Action, row.Disposition, row.AdminId, row.DecidedAt,
            row.MfaVerifiedAt, command.Reason, command.Evidence, row.TermId);
    }

    public async Task<bool> SameDecisionAsync(
        Guid account,
        PaymentReviewDecision decision,
        ReviewPaymentCommand command,
        CancellationToken ct)
    {
        var row = await FindReviewDecisionRowAsync(account, decision.OperationKey, true, ct);
        return row is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(ReviewProtector(account, row.CaseId, row.OperationKey).Unprotect(row.ProtectedPayload)),
            Encoding.UTF8.GetBytes(Canonical(command)));
    }

    public async Task SaveDecisionAsync(
        (Guid Account, Guid Order) target,
        AdminSessionCaller caller,
        PaymentReviewDecision decision,
        ReviewPaymentCommand command,
        (string? AcceptedSourceHash, string? RecoveryPolicy) recovery,
        CancellationToken ct)
    {
        var (account, order) = target;
        var (acceptedSourceHash, recoveryPolicy) = recovery;
        var protectedPayload = ReviewProtector(account, decision.CaseId, decision.OperationKey).Protect(Canonical(command));
        {
            var statementRow = new Intelibill.Licensing.Infrastructure.Data.Records.PaymentReviewDecisionRecord
            {

                AccountId = account,
                CaseId = decision.CaseId,
                OperationKey = decision.OperationKey,
                AdminId = caller.AdminId,
                SessionId = caller.SessionId,
                Action = decision.Action,
                Disposition = decision.Disposition,
                MfaVerifiedAt = decision.MfaVerifiedAt,
                DecidedAt = decision.DecidedAt,
                ProtectedPayload = protectedPayload,
                TermId = decision.TermId,
                AcceptedSourceHash = acceptedSourceHash,
                ReviewedSourceHash = command.SourceHash,
                RecoveryPolicy = recoveryPolicy,
            };
            await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
            {
                statementWrite.Add(statementRow);
                await statementWrite.SaveChangesAsync(ct);
            }
        }

        await BillingChangeVersions.OrderAsync(db, account, order, ct);
    }

    private Task<ReviewDecisionRow?> FindReviewDecisionRowAsync(
        Guid account,
        Guid key,
        bool byOperation,
        CancellationToken ct) =>
        (
        from persistedRow69 in db.Set<Intelibill.Licensing.Infrastructure.Data.Records.PaymentReviewDecisionRecord>()
        .AsNoTracking()
        where ((persistedRow69.AccountId == account)
            && (byOperation ? (persistedRow69.OperationKey == key) : (persistedRow69.CaseId == key)))
        select new ReviewDecisionRow(
            persistedRow69.CaseId,
            persistedRow69.OperationKey,
            persistedRow69.Disposition,
            persistedRow69.AdminId,
            persistedRow69.DecidedAt,
            persistedRow69.MfaVerifiedAt,
            persistedRow69.ProtectedPayload,
            (Guid?)persistedRow69.TermId))
        .SingleOrDefaultAsync(ct);

    private IDataProtector ReviewProtector(Guid account, Guid id, Guid key) =>
        protection.CreateProtector("InteliBill.Licensing.PaymentReview/1", account.ToString("D"), id.ToString("D"), key.ToString("D"));

    private static string Canonical(ReviewPaymentCommand command) =>
        JsonSerializer.Serialize(command with { Reason = command.Reason.Trim(), Evidence = command.Evidence.Trim() });

    private sealed record ReviewDecisionRow(Guid CaseId, Guid OperationKey, string Disposition, Guid AdminId, DateTimeOffset DecidedAt,
        DateTimeOffset MfaVerifiedAt, string ProtectedPayload, Guid? TermId);
}
