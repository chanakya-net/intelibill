using Intelibill.Application.Common.Time;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class OfflineReconciliationControllerTests
{
    // RF1: a lease that expired before the server first saw the invoice — reviewed, then posted once under its number.
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task ReviewedHistoricalSubmission_PreservesNumberAndPostsOnce()
#pragma warning restore CA1506
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var invoice = InvoiceAt(lease, 0);
        var soldAt = DateTimeOffset.UtcNow.AddDays(-6);
        await ExpireLeaseAsync(lease.GetProperty("leaseId").GetGuid(), soldAt);
        var clientSaleId = NewClientSaleId();
        var payload = Payload(clientSaleId, invoice, stock, 1m, soldAt, owner.UserId);

        var held = await SyncAsync(client, owner.Token, payload);
        Assert.Equal("NeedsReview", held.GetProperty("status").GetString());
        Assert.Equal(
            Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code,
            held.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = held.GetProperty("reviewCaseId").GetGuid();

        var detail = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal("IssueTimingReview", detail.GetProperty("issueType").GetString());
        Assert.Equal([Errors.OfflineReconciliation.HistoricalLeaseReviewRequired.Code], Strings(detail.GetProperty("reasonCodes")));
        var submission = detail.GetProperty("submission");
        Assert.Equal("Sync", submission.GetProperty("source").GetString());
        Assert.Equal(owner.UserId, submission.GetProperty("submittedBy").GetProperty("userId").GetGuid());
        Assert.Equal(lease.GetProperty("leaseId").GetGuid(), submission.GetProperty("originalLeaseId").GetGuid());
        var snapshot = submission.GetProperty("invoice");
        Assert.Equal(invoice, snapshot.GetProperty("invoiceNumber").GetString());
        Assert.Equal(118m, snapshot.GetProperty("totalAmount").GetDecimal());
        Assert.Equal("Cash", snapshot.GetProperty("paymentMethod").GetString());
        var line = Assert.Single(snapshot.GetProperty("lines").EnumerateArray());
        Assert.Equal(1m, line.GetProperty("quantity").GetDecimal());
        Assert.Equal("B-001", line.GetProperty("batchNumber").GetString());
        Assert.Equal(
            ["RetryHistoricalLease", "ReconcileTillSale", "LinkExistingSale", "Escalate"],
            Strings(detail.GetProperty("availableActions")));

        var retried = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "Cashier was offline all week");
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        var resolved = await retried.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
        Assert.Equal("RetryHistoricalLease", resolved.GetProperty("resolution").GetString());
        var saleId = resolved.GetProperty("saleId").GetGuid();

        var resent = await SyncAsync(client, owner.Token, payload);
        Assert.Equal("duplicate", resent.GetProperty("status").GetString());
        Assert.Equal(saleId, resent.GetProperty("saleId").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.SingleAsync(s => s.ShopId == owner.ShopId && s.InvoiceNumber == invoice);
        Assert.Equal(saleId, sale.Id);
        Assert.Equal(clientSaleId, sale.ClientSaleId);
        Assert.Equal(owner.UserId, sale.ActorUserId);
        var envelope = await db.OfflineSubmissions.SingleAsync(s => s.ClientSaleId == clientSaleId);
        Assert.Equal(saleId, envelope.SaleId);
        Assert.Equal(envelope.PayloadHash, sale.RequestHash);
        // The jsonb round trip must reproduce the stored hash, or a resend would conflict instead of replaying.
        var stored = OfflineSubmissionPayload.Deserialize(envelope.PayloadJson)!;
        Assert.Equal(envelope.PayloadHash, OfflineSaleSyncIdempotencyHasher.ComputeHash(owner.ShopId, Device, stored));
        Assert.Equal(9m, (await db.InventoryBatches.SingleAsync(b => b.Id == stock.BatchId)).Quantity);
        Assert.Equal(
            1,
            await db.StockTransactions.CountAsync(
                t => t.InventoryBatchId == stock.BatchId && t.TransactionType == StockTransactionType.Out));
        var issue = await db.ReconciliationIssues.SingleAsync(i => i.Id == caseId);
        Assert.Equal(saleId, issue.SaleId);
        Assert.Equal(ReconciliationCaseStatus.Resolved, issue.Status);
    }

    // RF2: a changed resend is kept as evidence; only an authorized link closes it, and the sale never changes.
    [Fact]
    public async Task ConflictingEnvelope_RetainedAndLinkedToOriginal()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var invoice = await FirstLeasedInvoiceNumberAsync(client, owner.Token);
        var clientSaleId = NewClientSaleId();
        var soldAt = DateTimeOffset.UtcNow;

        var created = await SyncAsync(client, owner.Token, Payload(clientSaleId, invoice, stock, 1m, soldAt, owner.UserId));
        Assert.Equal("created", created.GetProperty("status").GetString());
        var saleId = created.GetProperty("saleId").GetGuid();

        var conflicting = await SyncAsync(client, owner.Token, Payload(clientSaleId, invoice, stock, 2m, soldAt, owner.UserId));
        Assert.Equal("NeedsReview", conflicting.GetProperty("status").GetString());
        Assert.Equal(Errors.Sale.IdempotencyConflict.Code, conflicting.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = conflicting.GetProperty("reviewCaseId").GetGuid();

        var detail = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal(saleId, detail.GetProperty("saleId").GetGuid());
        Assert.Equal(236m, detail.GetProperty("submission").GetProperty("invoice").GetProperty("totalAmount").GetDecimal());
        Assert.Equal(["LinkExistingSale", "Escalate"], Strings(detail.GetProperty("availableActions")));

        var linked = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "LinkExistingSale",
            "The first upload is the printed bill",
            saleId);
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        var resolved = await linked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
        Assert.Equal(saleId, resolved.GetProperty("linkedOperationId").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.SingleAsync(s => s.ClientSaleId == clientSaleId);
        Assert.Equal(118m, sale.TotalAmount);
        var envelopes = await db.OfflineSubmissions.Where(s => s.ClientSaleId == clientSaleId).ToListAsync();
        Assert.Equal(2, envelopes.Count);
        Assert.Equal(saleId, envelopes.Single(e => e.PayloadHash == sale.RequestHash).SaleId);
        Assert.Null(envelopes.Single(e => e.PayloadHash != sale.RequestHash).SaleId);
        Assert.Equal(9m, (await db.InventoryBatches.SingleAsync(b => b.Id == stock.BatchId)).Quantity);
    }

    // A removed cashier's unsynced invoice comes back through the owner: reviewed, posted once as the cashier's, access never restored.
    [Fact]
    public async Task RevokedCashierBundle_OwnerRecoveryPreservesIssuerAndPostsOnce()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var staff = await AddStaffAsync(client, owner);

        // The cashier's earlier sync from the device is the device history that verifies them later.
        var synced = await SyncAsync(
            client,
            staff.Token,
            Payload(NewClientSaleId(), InvoiceAt(lease, 0), stock, 1m, DateTimeOffset.UtcNow, staff.UserId));
        Assert.Equal("created", synced.GetProperty("status").GetString());
        await RemoveMembershipAsync(client, owner, staff.UserId);

        var clientSaleId = NewClientSaleId();
        var invoice = InvoiceAt(lease, 1);
        // Sold inside the lease window (reserved at the start of this test), by the cashier whose membership is already removed.
        var invoicesJson = InvoicesJson(Payload(clientSaleId, invoice, stock, 2m, DateTimeOffset.UtcNow, staff.UserId));
        var operationId = $"recovery-{Guid.NewGuid():N}";

        using var submitted = await SubmitBundleAsync(client, owner.Token, owner.ShopId, invoicesJson, operationId);
        var body = await ReadRecoveryAsync(submitted);
        Assert.Equal(operationId, body.GetProperty("operationId").GetString());
        var row = Assert.Single(body.GetProperty("results").EnumerateArray());
        Assert.Equal("ReviewOpened", row.GetProperty("status").GetString());
        Assert.Equal(clientSaleId, row.GetProperty("clientSaleId").GetString());
        Assert.Equal(invoice, row.GetProperty("invoiceNumber").GetString());
        Assert.Equal(
            Errors.OfflineReconciliation.RecoveryReviewRequired.Code,
            row.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = row.GetProperty("caseId").GetGuid();

        using (var replayed = await SubmitBundleAsync(client, owner.Token, owner.ShopId, invoicesJson, operationId))
        {
            Assert.Equal(caseId, (await ReadRecoveryAsync(replayed)).GetProperty("results")[0].GetProperty("caseId").GetGuid());
        }

        var detail = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal("RecoveryReview", detail.GetProperty("issueType").GetString());
        Assert.Equal("Open", detail.GetProperty("status").GetString());
        Assert.Equal([Errors.OfflineReconciliation.RecoveryReviewRequired.Code], Strings(detail.GetProperty("reasonCodes")));
        var submission = detail.GetProperty("submission");
        Assert.Equal("Recovery", submission.GetProperty("source").GetString());
        Assert.Equal(staff.UserId, submission.GetProperty("originalIssuer").GetProperty("userId").GetGuid());
        Assert.Equal("Sam Staff", submission.GetProperty("originalIssuer").GetProperty("displayName").GetString());
        Assert.Equal(owner.UserId, submission.GetProperty("submittedBy").GetProperty("userId").GetGuid());
        Assert.Equal(operationId, submission.GetProperty("recoveryOperationId").GetString());
        Assert.Equal(lease.GetProperty("leaseId").GetGuid(), submission.GetProperty("originalLeaseId").GetGuid());
        Assert.Equal(
            ["RetryHistoricalLease", "ReconcileTillSale", "LinkExistingSale", "Escalate"],
            Strings(detail.GetProperty("availableActions")));

        var retried = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "Recovered from the retired till");
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        var saleId = (await retried.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();

        using var resubmitted = await SubmitBundleAsync(client, owner.Token, owner.ShopId, invoicesJson);
        var again = Assert.Single((await ReadRecoveryAsync(resubmitted)).GetProperty("results").EnumerateArray());
        Assert.Equal("AlreadyPosted", again.GetProperty("status").GetString());
        Assert.Equal(saleId, again.GetProperty("saleId").GetGuid());

        await VerifyRecoveredCashierSaleAsync(owner, stock, staff, clientSaleId, invoice, saleId);

        // Recovery never restores the cashier's access.
        using var staffRead = await SendAsync(client, HttpMethod.Get, $"{Route}?status=open", staff.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, staffRead.StatusCode);
    }

    private async Task VerifyRecoveredCashierSaleAsync(
        OwnerContext owner,
        StockContext stock,
        StaffContext staff,
        string clientSaleId,
        string invoice,
        Guid saleId)
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var sale = await db.Sales.SingleAsync(s => s.ShopId == owner.ShopId && s.ClientSaleId == clientSaleId);
            Assert.Equal(saleId, sale.Id);
            Assert.Equal(invoice, sale.InvoiceNumber);
            Assert.Equal(staff.UserId, sale.ActorUserId);
            var movement = await db.StockTransactions.SingleAsync(t => t.ShopId == owner.ShopId && t.ReferenceNumber == invoice);
            Assert.Equal(-2m, movement.Quantity);
            Assert.Equal(owner.UserId, movement.CreatedBy);
            Assert.Equal(staff.UserId, movement.PerformedBy);
            Assert.Equal(7m, (await db.InventoryBatches.SingleAsync(b => b.Id == stock.BatchId)).Quantity);
            var envelope = await db.OfflineSubmissions.SingleAsync(s => s.ClientSaleId == clientSaleId);
            Assert.Equal(OfflineSubmissionSource.Recovery, envelope.Source);
            Assert.Equal(saleId, envelope.SaleId);
            Assert.Equal(
                MembershipStatus.Removed,
                (await db.ShopMemberships.AsNoTracking().SingleAsync(m => m.ShopId == owner.ShopId && m.UserId == staff.UserId)).Status);
        }
    }

    [Fact]
    public async Task RecoveryBundle_ForgedIssuerOrForeignLease_Rejected()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var otherDeviceLease = await ReserveInvoiceLeaseAsync(client, owner.Token, "device-2");
        var staff = await AddStaffAsync(client, owner);
        var foreign = await CreateOwnerAsync(client);

        var forgedId = NewClientSaleId();
        var foreignLeaseId = NewClientSaleId();
        var invoicesJson = InvoicesJson(
            Payload(forgedId, InvoiceAt(lease, 0), stock, 1m, DateTimeOffset.UtcNow, foreign.UserId),
            Payload(foreignLeaseId, InvoiceAt(otherDeviceLease, 0), stock, 1m, DateTimeOffset.UtcNow, owner.UserId));

        using var submitted = await SubmitBundleAsync(client, owner.Token, owner.ShopId, invoicesJson);
        var results = (await ReadRecoveryAsync(submitted)).GetProperty("results");
        Assert.Equal(2, results.GetArrayLength());
        Assert.Equal("Rejected", results[0].GetProperty("status").GetString());
        Assert.Equal(Errors.Recovery.IssuerMismatch.Code, results[0].GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, results[0].GetProperty("caseId").ValueKind);
        Assert.Equal("Rejected", results[1].GetProperty("status").GetString());
        Assert.Equal(Errors.Recovery.LeaseNotOwned.Code, results[1].GetProperty("errors")[0].GetProperty("code").GetString());

        // The invoices text no longer matches the checksum computed over what was exported.
        var checksum = Checksum(invoicesJson);
        var edited = invoicesJson.Replace("\"quantity\":1", "\"quantity\":3", StringComparison.Ordinal);
        Assert.NotEqual(invoicesJson, edited);
        using var tampered = await SubmitBundleAsync(client, owner.Token, owner.ShopId, edited, checksum: checksum);
        await AssertProblemAsync(tampered, HttpStatusCode.BadRequest, Errors.Recovery.BundleChecksumMismatch.Code);

        using var otherShop = await SubmitBundleAsync(client, owner.Token, foreign.ShopId, invoicesJson);
        await AssertProblemAsync(otherShop, HttpStatusCode.BadRequest, Errors.Recovery.BundleShopMismatch.Code);

        using var missingChecksum = await PostRecoveryAsync(
            client,
            owner.Token,
            $"{{\"operationId\":\"recovery-{Guid.NewGuid():N}\"," +
            $"\"bundle\":{{\"format\":\"intelibill.offline-recovery\",\"version\":1,\"shopId\":\"{owner.ShopId}\"," +
            $"\"deviceId\":\"{Device}\",\"exportedAt\":\"{DateTimeOffset.UtcNow:O}\",\"invoices\":{invoicesJson}}}}}");
        await AssertProblemAsync(missingChecksum, HttpStatusCode.BadRequest, Errors.Recovery.BundleInvalid.Code);

        using var staffCaller = await SubmitBundleAsync(client, staff.Token, owner.ShopId, invoicesJson);
        Assert.Equal(HttpStatusCode.Forbidden, staffCaller.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.OfflineSubmissions.AnyAsync(s => s.ShopId == owner.ShopId));
        Assert.False(await db.ReconciliationIssues.AnyAsync(i => i.ShopId == owner.ShopId));
        Assert.False(await db.Sales.AnyAsync(s => s.ShopId == owner.ShopId));
    }

    // A recovery review and the cashier's own late sync of the same invoice end in one sale.
    [Fact]
    public async Task RecoveryAndLateSync_OneEconomicEffect()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var staff = await AddStaffAsync(client, owner);
        await SyncAsync(
            client,
            staff.Token,
            Payload(NewClientSaleId(), InvoiceAt(lease, 0), stock, 1m, DateTimeOffset.UtcNow, staff.UserId));

        var clientSaleId = NewClientSaleId();
        var invoice = InvoiceAt(lease, 1);
        var payload = Payload(clientSaleId, invoice, stock, 1m, DateTimeOffset.UtcNow, staff.UserId);
        using var submitted = await SubmitBundleAsync(client, owner.Token, owner.ShopId, InvoicesJson(payload));
        var row = Assert.Single((await ReadRecoveryAsync(submitted)).GetProperty("results").EnumerateArray());
        Assert.Equal("ReviewOpened", row.GetProperty("status").GetString());
        var caseId = row.GetProperty("caseId").GetGuid();

        var late = await SyncAsync(client, staff.Token, payload);
        Assert.Equal("created", late.GetProperty("status").GetString());
        var saleId = late.GetProperty("saleId").GetGuid();

        var detail = await GetCaseAsync(client, owner.Token, caseId);
        var retried = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "The cashier synced it after all");
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        var resolved = await retried.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
        Assert.Equal(saleId, resolved.GetProperty("saleId").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.Sales.CountAsync(s => s.ShopId == owner.ShopId && s.ClientSaleId == clientSaleId));
        Assert.Equal(1, await db.StockTransactions.CountAsync(t => t.ShopId == owner.ShopId && t.ReferenceNumber == invoice));
        Assert.Equal(8m, (await db.InventoryBatches.SingleAsync(b => b.Id == stock.BatchId)).Quantity);
        var envelope = await db.OfflineSubmissions.SingleAsync(s => s.ClientSaleId == clientSaleId);
        Assert.Equal(saleId, envelope.SaleId);
    }

    [Fact]
    public async Task BundleWithoutIssuer_EscalatesWithoutPosting()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);

        var clientSaleId = NewClientSaleId();
        using var submitted = await SubmitBundleAsync(
            client,
            owner.Token,
            owner.ShopId,
            InvoicesJson(Payload(clientSaleId, InvoiceAt(lease, 0), stock, 1m, DateTimeOffset.UtcNow, issuedByUserId: null)));
        var row = Assert.Single((await ReadRecoveryAsync(submitted)).GetProperty("results").EnumerateArray());
        Assert.Equal("Escalated", row.GetProperty("status").GetString());
        Assert.Equal(Errors.OfflineReconciliation.ProvenanceUnknown.Code, row.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = row.GetProperty("caseId").GetGuid();

        var detail = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal("ProvenanceReview", detail.GetProperty("issueType").GetString());
        Assert.Equal("Escalated", detail.GetProperty("status").GetString());
        // Nothing can post it; it closes only by linking a sale that carries this exact invoice (none yet).
        Assert.Equal(["LinkExistingSale"], Strings(detail.GetProperty("availableActions")));
        Assert.Empty(detail.GetProperty("linkCandidates").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("submission").GetProperty("originalIssuer").ValueKind);
        var escalation = Assert.Single(detail.GetProperty("events").EnumerateArray());
        Assert.Equal("Escalate", escalation.GetProperty("action").GetString());
        Assert.Equal(owner.UserId, escalation.GetProperty("actor").GetProperty("userId").GetGuid());
        Assert.Equal(Errors.OfflineReconciliation.ProvenanceUnknown.Description, escalation.GetProperty("reason").GetString());

        var forced = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "Post it anyway");
        await AssertProblemAsync(forced, HttpStatusCode.BadRequest, Errors.Reconciliation.ActionNotAllowed.Code);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Sales.AnyAsync(s => s.ShopId == owner.ShopId));
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(b => b.Id == stock.BatchId)).Quantity);
        Assert.Null((await db.OfflineSubmissions.SingleAsync(s => s.ClientSaleId == clientSaleId)).SaleId);
    }

    // I2 + I3: an invoice the sync path holds for its issue time keeps its one case when it also arrives in a
    // bundle, and that case shows the evidence a reviewer weighs before posting it as printed.
    [Fact]
    public async Task HeldFutureInvoiceInBundle_WaitsForSupportedHistoricalTime_ThenPostsAsPrinted()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var staff = await AddStaffAsync(client, owner);

        var clientSaleId = NewClientSaleId();
        var invoice = InvoiceAt(lease, 0);
        // A till clock running an hour fast.
        var soldAt = DateTimeOffset.UtcNow.AddHours(1);
        var payload = Payload(clientSaleId, invoice, stock, 1m, soldAt, staff.UserId);

        var held = await SyncAsync(client, staff.Token, payload);
        Assert.Equal("NeedsReview", held.GetProperty("status").GetString());
        Assert.Equal(Errors.OfflineReconciliation.IssueTimeInFuture.Code, held.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = held.GetProperty("reviewCaseId").GetGuid();

        using var submitted = await SubmitBundleAsync(client, owner.Token, owner.ShopId, InvoicesJson(payload));
        var row = Assert.Single((await ReadRecoveryAsync(submitted)).GetProperty("results").EnumerateArray());
        Assert.Equal("ReviewOpened", row.GetProperty("status").GetString());
        Assert.Equal(caseId, row.GetProperty("caseId").GetGuid());
        Assert.Equal(Errors.OfflineReconciliation.IssueTimeInFuture.Code, row.GetProperty("errors")[0].GetProperty("code").GetString());

        var detail = await GetCaseAsync(client, owner.Token, caseId);
        VerifyFutureInvoiceHold(lease, soldAt, detail);

        // A manager reason cannot certify a policy interval which is still in the future.
        using var premature = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "Till clock was an hour fast");
        Assert.Equal(HttpStatusCode.Conflict, premature.StatusCode);
        Assert.Contains("Expiry.ReviewRequired", await premature.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using (var pendingScope = _factory.Services.CreateScope())
        {
            var pendingDb = pendingScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await pendingDb.Sales.AnyAsync(x => x.ShopId == owner.ShopId));
            Assert.Equal(10m, (await pendingDb.InventoryBatches.SingleAsync(x => x.Id == stock.BatchId)).Quantity);
            var retained = await pendingDb.OfflineSubmissions.SingleAsync(x => x.ShopId == owner.ShopId);
            AssertSameInstant(soldAt, retained.ClaimedSoldAt);
            Assert.Null(retained.SaleId);
        }
        // Once that claimed instant is historical, the same baseline proof and envelope support it.
        _clock.Offset = TimeSpan.FromHours(2);
        var retried = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            detail.GetProperty("version").GetUInt32(),
            "RetryHistoricalLease",
            "Claimed issue time is now historical");
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        var saleId = (await retried.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.ReconciliationIssues.CountAsync(i => i.ShopId == owner.ShopId && i.ClientSaleId == clientSaleId));
        Assert.Equal(1, await db.OfflineSubmissions.CountAsync(s => s.ShopId == owner.ShopId && s.ClientSaleId == clientSaleId));
        var sale = await db.Sales.SingleAsync(s => s.Id == saleId);
        Assert.Equal(invoice, sale.InvoiceNumber);
        Assert.Equal(staff.UserId, sale.ActorUserId);
        // Posted with the time the bill carries, never rewritten.
        AssertSameInstant(soldAt, sale.SoldAt);
    }

    private static void VerifyFutureInvoiceHold(JsonElement lease, DateTimeOffset soldAt, JsonElement detail)
    {
        Assert.Equal("Open", detail.GetProperty("status").GetString());
        Assert.Equal([Errors.OfflineReconciliation.IssueTimeInFuture.Code], Strings(detail.GetProperty("reasonCodes")));
        Assert.Equal(
            ["RetryHistoricalLease", "ReconcileTillSale", "LinkExistingSale", "Escalate"],
            Strings(detail.GetProperty("availableActions")));
        var submission = detail.GetProperty("submission");
        Assert.Equal("Sync", submission.GetProperty("source").GetString());
        AssertSameInstant(soldAt, submission.GetProperty("claimedSoldAt").GetDateTimeOffset());
        Assert.True(submission.GetProperty("receivedAt").GetDateTimeOffset() < soldAt);
        AssertSameInstant(
            lease.GetProperty("reservedAt").GetDateTimeOffset(),
            submission.GetProperty("leaseReservedAt").GetDateTimeOffset());
        AssertSameInstant(lease.GetProperty("expiresAt").GetDateTimeOffset(), submission.GetProperty("leaseExpiresAt").GetDateTimeOffset());
    }
}
