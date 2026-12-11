using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

public sealed partial class LicenceHistoryReviewLicensingTests
{
    private static ReconciliationIssue AddObservedHistoryCase(
        ApplicationDbContext migratorDb,
        Shop shopA,
        OfflineSubmission envNew)
    {
        // 2. Type 15 + observation work; multiple non-history variances coexist; duplicate type 15 fails.
        var newCase = ReconciliationIssue.Create(
            shopA.Id, null, "client-new", "dev-mig", ReconciliationIssueType.LicenseHistoryReview,
            "OfflineLicenceHistory.EvidenceUnsupported", "Typed #904 case", Guid.NewGuid(),
            invoiceNumber: "A/2627/000002", offlineSubmissionId: envNew.Id);
        var var1 = ReconciliationIssue.Create(
            shopA.Id, null, "client-new", "dev-mig", ReconciliationIssueType.PricingVariance,
            "offline_sync.pricing_variance",
            "Price diff",
            Guid.NewGuid(),
            invoiceNumber: "A/2627/000002",
            offlineSubmissionId: envNew.Id);
        var var2 = ReconciliationIssue.Create(
            shopA.Id, null, "client-new", "dev-mig", ReconciliationIssueType.DiscountVariance,
            "offline_sync.discount_variance",
            "Discount diff",
            Guid.NewGuid(),
            invoiceNumber: "A/2627/000002",
            offlineSubmissionId: envNew.Id);
        migratorDb.ReconciliationIssues.AddRange(newCase, var1, var2);
        return newCase;
    }

    private static async Task VerifyForeignCaseHiddenAsync(
        Shop shopB,
        NpgsqlConnection runtimeConn,
        NpgsqlTransaction txB)
    {
        await using (var setB = new NpgsqlCommand(
            $"SELECT set_config('app.active_shop_id', '{shopB.Id:D}', true)",
            runtimeConn,
            txB))
        {
            await setB.ExecuteNonQueryAsync(Ct);
        }

        await using (var countCmd = new NpgsqlCommand(
            "SELECT count(*) FROM public.license_history_review_observations",
            runtimeConn,
            txB))
        {
            Assert.Equal(0L, (long)(await countCmd.ExecuteScalarAsync(Ct))!);
        }
    }

    private static async Task VerifyOwnCaseVisibleAsync(
        Shop shopA,
        NpgsqlConnection runtimeConn,
        NpgsqlTransaction txA)
    {
        await using (var setA = new NpgsqlCommand(
            $"SELECT set_config('app.active_shop_id', '{shopA.Id:D}', true)",
            runtimeConn,
            txA))
        {
            await setA.ExecuteNonQueryAsync(Ct);
        }

        await using (var countCmd = new NpgsqlCommand(
            "SELECT count(*) FROM public.license_history_review_observations",
            runtimeConn,
            txA))
        {
            Assert.Equal(1L, (long)(await countCmd.ExecuteScalarAsync(Ct))!);
        }
    }

    private async Task ApplyWithReleaseAsync(Binding binding, DateTimeOffset end, long revision, long releasedRevision)
    {
        await using var db = Open(RestrictedRuntimeRole.ConnectionStringFor(Migrator));
        var now = _clock.Now;
        var snapshot = new EntitlementSnapshotV1(1, EntitlementSnapshotsV1.PolicyVersion, Guid.NewGuid(),
            binding.Account, binding.Shop, binding.Request,
            new(revision, now, "Unrestricted", releasedRevision),
            new(revision, now, "Active", binding.Term, "Paid", now.AddDays(-1), end, end, 2, 3));
        var body = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var proof = new VerifiedServiceAssertion(Guid.NewGuid(), "test-key", "test-public-key", now, now.AddMinutes(1),
            SignedServiceAssertion.Digest(body), "fixture-verified-assertion");
        var fence = new ShopLicenceFence(db, new LicenceActionPolicy(), _clock);
        var result = await new EntitlementProjectionStore(db, _clock, fence).ApplyAsync(snapshot, body, proof, Ct);
        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
    }

    private sealed class ToggleKeyEvidenceStore(IOfflineLicenceEvidenceStore inner, Func<bool> hideKey) : IOfflineLicenceEvidenceStore
    {
        public bool IsBeingReserved(InvoiceLease lease) => inner.IsBeingReserved(lease);
        public Task<OfflineAuthFacts?> ReadAuthAsync(Guid shopId, Guid userId, Guid sessionId, DateTimeOffset now, CancellationToken ct) =>
            inner.ReadAuthAsync(shopId, userId, sessionId, now, ct);
        public Task<ErrorOr<T>> ExecuteInSavepointAsync<T>(string name, Func<Task<ErrorOr<T>>> action, CancellationToken ct) =>
            inner.ExecuteInSavepointAsync(name, action, ct);
        public Task<bool> HasConflictingReceiptAsync(
            Guid shopId,
            string deviceId,
            string clientSaleId,
            string invoiceNumber,
            string payloadHash,
            CancellationToken ct) =>
            inner.HasConflictingReceiptAsync(shopId, deviceId, clientSaleId, invoiceNumber, payloadHash, ct);
        public Task<Guid?> FindConflictingReceiptIdAsync(
            Guid shopId,
            string deviceId,
            string clientSaleId,
            string invoiceNumber,
            string payloadHash,
            CancellationToken ct) =>
            inner.FindConflictingReceiptIdAsync(shopId, deviceId, clientSaleId, invoiceNumber, payloadHash, ct);
        public Task<bool> HasGrantForLeaseAsync(Guid shopId, Guid leaseId, CancellationToken ct) =>
            inner.HasGrantForLeaseAsync(shopId, leaseId, ct);
        public void StageGrant(OfflineLicenseGrant grant) => inner.StageGrant(grant);
        public Task<OfflineLicenseGrant?> FindGrantAsync(Guid shopId, Guid grantId, CancellationToken ct) =>
            inner.FindGrantAsync(shopId, grantId, ct);
        public Task<InvoiceLease?> FindLeaseAsync(Guid shopId, Guid leaseId, CancellationToken ct) =>
            inner.FindLeaseAsync(shopId, leaseId, ct);
        public Task<OfflineShopTaxProfileFacts?> ReadShopTaxProfileAsync(Guid shopId, CancellationToken ct) =>
            inner.ReadShopTaxProfileAsync(shopId, ct);
        public Task<OfflineSnapshotFacts> ReadSnapshotAsync(Guid shopId, Guid snapshotId, CancellationToken ct) =>
            inner.ReadSnapshotAsync(shopId, snapshotId, ct);
        public Task<OfflineLicensePermit?> FindPermitAsync(Guid shopId, Guid snapshotId, CancellationToken ct) =>
            inner.FindPermitAsync(shopId, snapshotId, ct);
        public Task<OfflineLicensePermit?> FindPermitByIdAsync(Guid shopId, Guid permitId, CancellationToken ct) =>
            inner.FindPermitByIdAsync(shopId, permitId, ct);
        public Task<IReadOnlyList<LicenseGrantEvidence>> ReadGrantEvidenceAsync(
            Guid shopId,
            Guid accountId,
            Guid affiliationRequestId,
            CancellationToken ct) =>
            inner.ReadGrantEvidenceAsync(shopId, accountId, affiliationRequestId, ct);
        public Task<DateTimeOffset?> ReadCoverageCutoffAsync(OfflineLicenseGrant grant, CancellationToken ct) =>
            inner.ReadCoverageCutoffAsync(grant, ct);
        public Task<ErrorOr<Success>> RetainKeyAsync(
            Guid shopId,
            string keyId,
            byte[] publicKey,
            DateTimeOffset now,
            CancellationToken ct) =>
            inner.RetainKeyAsync(shopId, keyId, publicKey, now, ct);
        public Task<byte[]?> FindKeyAsync(Guid shopId, string keyId, CancellationToken ct) =>
            hideKey() ? Task.FromResult<byte[]?>(null) : inner.FindKeyAsync(shopId, keyId, ct);
        public Task<bool> TryInsertPermitAsync(OfflineLicensePermit permit, CancellationToken ct) =>
            inner.TryInsertPermitAsync(permit, ct);
    }
}
