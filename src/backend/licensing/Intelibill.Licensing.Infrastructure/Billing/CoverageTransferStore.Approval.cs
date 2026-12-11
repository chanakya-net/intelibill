using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal sealed partial class CoverageTransferStore : ICoverageTransferApprovalStore
{

    public Task<TransferSummary[]> ListAdminAsync(
        Guid source,
        CancellationToken ct) =>
        db.Set<CoverageTransferProposalRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.SourceAccountId == source)
        .OrderByDescending(persistedRow => persistedRow.CreatedAt)
        .ThenBy(persistedRow => persistedRow.TransferId)
        .Take(CoverageTransfersV1.PageSize)
        .Select(
            persistedRow => new TransferSummary(
            persistedRow.TransferId,
            persistedRow.ShopId,
            persistedRow.ShopName,
            persistedRow.DestinationAccountId,
            persistedRow.CreatedAt,
            persistedRow.ExpiresAt))
        .ToArrayAsync(ct);

    public async Task<ErrorOr<TransferReview>> ReviewAsync(Guid source, Guid transfer, CancellationToken ct)
    {
        var now = EntitlementSnapshotsV1.Instant(clock);
        if (await ProposalAsync(transfer, now, ct) is not { } p
                || p.SourceAccountId != source)
        {
            return Errors.Coverage.TransferNotFound;
        }

        var rows = await ConsentsAsync(transfer, ct);
        var consents = Purposes
            .Select(purpose => Status(purpose, rows)).ToArray();
        var live = await terms.SourceAsync(source, p.SourceTermId, now, ct);
        var cutover = p.CutoverAt ?? p.SourcePaidThroughAt;
        var blocker = p.Blocker ?? (live is not { Basis: "Paid", Suspended: false, Closed: false, Superseded: false } ? "SourceChanged" : p
            .ObservedPermitDeadline > cutover ? "OutstandingPermit" : consents.FirstOrDefault(
            c => c.Status != CoverageTransfersV1.Accepted)?.Status);
        var sourceTerms = await SchedulesAsync(source, transfer, ct);
        await SetAccountAsync(p.DestinationAccountId, ct);
        var destinationTerms = await SchedulesAsync(p.DestinationAccountId, transfer, ct);
        await SetAccountAsync(source, ct);
        var digest = CheckoutOrdersV1.Digest(
                "coverage-transfer-review/1",
                p.TermsDigest,
                live?.MemberAllowance,
                Purposes
            .Select(purpose => Current(purpose, rows)?.EventId).ToArray(),
                sourceTerms,
                destinationTerms);
        var key = await db.Set<CoverageTransferApprovalRecord>()
            .AsNoTracking()
            .Where(persistedRow => persistedRow.TransferId == transfer)
            .Select(persistedRow => (Guid?)persistedRow.OperationKey)
            .SingleOrDefaultAsync(ct);
        var approval = key is { } operation ? await LookupAsync(source, operation, ct) : null;
        return new TransferReview(
                transfer,
                p.ProposalRevision,
                p.TermsDigest,
                source,
                p.SourceAccountName,
                p.DestinationAccountId,
                Current(CoverageTransfersV1.DestinationBillingOwner, rows)?.AccountName,
                p.ShopId,
                p.ShopName,
                p.SourceAffiliationId,
                p.SourceTermId,
                p.Treatment,
                cutover,
                p.SourcePaidThroughAt,
                p.ExpiresAt,
                live?.MemberAllowance,
                sourceTerms,
                destinationTerms,
                consents,
                p.ObservedPermitCount,
                p.ObservedPermitDeadline,
                true,
                blocker,
                digest,
                approval?.Approval.State);
    }

    private Task<int> SetAccountAsync(
        Guid account,
        CancellationToken ct) =>
        db.SetLocalConfigAsync(LicensingSessionSetting.BillingAccountId, account.ToString("D"), ct);

    private Task<TransferSchedule[]> SchedulesAsync(
        Guid account,
        Guid transfer,
        CancellationToken ct) =>
        db.Set<CoverageTransferEvidenceRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.TransferId == transfer))
        .OrderBy(persistedRow => persistedRow.TermId)
        .Select(
            persistedRow => new TransferSchedule(
            persistedRow.TermId,
            persistedRow.StartsAt,
            (DateTimeOffset?)persistedRow.PaidThroughAt,
            (DateTimeOffset?)persistedRow.AccessEndsAt))
        .ToArrayAsync(ct);
}
