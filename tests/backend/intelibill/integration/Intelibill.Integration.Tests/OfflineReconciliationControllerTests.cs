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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
/// <summary>
/// The reconciliation console against real PostgreSQL: case reads, the allowlisted resolution
/// actions, their idempotency and row-version checks, and tenant isolation.
/// </summary>
[Collection("Integration Tests")]
public sealed partial class OfflineReconciliationControllerTests : IAsyncLifetime, IDisposable
#pragma warning restore CA1506
{
    private const string Device = "device-1";
    private const string Route = "/api/offline-reconciliation";

    // The web client's JSON.stringify output for the invoices array: camelCase, enums as numbers.
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ApiWebApplicationFactory _factory;
    private readonly MovingClock _clock = new();
    private sealed class MovingClock : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }
    public OfflineReconciliationControllerTests(PostgreSqlTestFixture fixture)
    {
        _factory = new(fixture, clock: _clock);
    }

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task IssuedV1BelowCost_ReplayAndRetryPreservePayloadHashDocumentAndSingleEconomicCase()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 10m);
        var invoice = await FirstLeasedInvoiceNumberAsync(client, owner.Token);
        var clientSaleId = NewClientSaleId();
        var payload = new
        {
            clientSaleId,
            invoiceNumber = invoice,
            soldAt = DateTimeOffset.UtcNow,
            issuedByUserId = owner.UserId,
            calculationVersion = 1,
            paymentMethod = 1,
            paidAmount = 82.6m,
            dueAmount = 0m,
            subtotalBeforeDiscount = 100m,
            totalBeforeDiscount = 118m,
            totalDiscountAmount = 30m,
            totalTaxAmount = 12.6m,
            totalAmount = 82.6m,
            saleDiscountOverrideType = 0,
            saleDiscountOverrideValue = 0m,
            items = new[] { new { barcode = stock.Barcode, batchNumber = "B-001", itemName = "Test Item", quantity = 1m,
                costPrice = 80m, salesPrice = 100m, mrp = 120m, taxRatePercent = 18m, isPriceIncludingTax = false,
                inventoryBatchId = stock.BatchId, preTaxAmountBeforeDiscount = 100m, itemDiscountAmount = 30m,
                saleDiscountAmount = 0m, taxableAmount = 70m, taxAmount = 12.6m, totalAmount = 82.6m,
                itemDiscountOverrideType = 2, itemDiscountOverrideValue = 30m } }
        };
        var originalJson = JsonSerializer.Serialize(payload, WebJsonOptions);
        var frozen = JsonSerializer.Deserialize<OfflineSaleSyncCommand>(originalJson, WebJsonOptions)!;
        var expectedHash = OfflineSaleSyncIdempotencyHasher.ComputeHash(owner.ShopId, Device, frozen);
        var first = await SyncAsync(client, owner.Token, payload);
        Assert.Equal("SyncedWithWarnings", first.GetProperty("status").GetString());
        var saleId = first.GetProperty("saleId").GetGuid();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var before = await db.Sales.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        var document = JsonSerializer.Serialize(before.InvoiceDocument, WebJsonOptions);
        Assert.Equal(expectedHash, before.RequestHash);
        Assert.Equal(82.6m, before.TotalAmount);
        Assert.Equal(70m, before.Items.Single().TaxableAmount);
        Assert.Equal(80m, before.Items.Single().CostPrice);
        Assert.Equal(30m, before.Items.Single().ItemDiscountAmount);
        var issue = await db.ReconciliationIssues.AsNoTracking().SingleAsync(
            r => r.ShopId == owner.ShopId && r.ClientSaleId == clientSaleId && r.Code == "offline_sync.below_recorded_cost");
        var second = await SyncAsync(client, owner.Token, payload);
        Assert.Equal("duplicate", second.GetProperty("status").GetString());
        Assert.Equal(saleId, second.GetProperty("saleId").GetGuid());
        Assert.Equal(originalJson, JsonSerializer.Serialize(payload, WebJsonOptions));
        Assert.Equal(1, await db.Sales.CountAsync(s => s.ShopId == owner.ShopId && s.ClientSaleId == clientSaleId));
        Assert.Equal(
            1,
            await db.ReconciliationIssues.CountAsync(
                r => r.ShopId == owner.ShopId && r.ClientSaleId == clientSaleId && r.Code == "offline_sync.below_recorded_cost"));
        Assert.Equal(
            issue.Id,
            (await db.ReconciliationIssues.AsNoTracking().SingleAsync(
                r => r.ShopId == owner.ShopId && r.ClientSaleId == clientSaleId && r.Code == "offline_sync.below_recorded_cost")).Id);
        var after = await db.Sales.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        Assert.Equal(expectedHash, after.RequestHash);
        Assert.Equal(document, JsonSerializer.Serialize(after.InvoiceDocument, WebJsonOptions));
        Assert.Equal(before.TotalAmount, after.TotalAmount);
        var envelope = await db.OfflineSubmissions.AsNoTracking().SingleAsync(
            e => e.ShopId == owner.ShopId && e.ClientSaleId == clientSaleId);
        Assert.Equal(expectedHash, envelope.PayloadHash);
        var stored = JsonSerializer.Deserialize<OfflineSaleSyncCommand>(envelope.PayloadJson, WebJsonOptions)!;
        Assert.Equal(1, stored.CalculationVersion);
        Assert.Equal(expectedHash, OfflineSaleSyncIdempotencyHasher.ComputeHash(owner.ShopId, Device, stored));
        Assert.Equal(70m, stored.Items.Single().TaxableAmount);
    }

    // RF3: printed 5 / consumed 3 is closed only by procurement evidence, never by acknowledgment.
    [Fact]
    public async Task StockShortage_ResolutionLinksCorrection_ClosesBatchAtZero()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 3m);
        var invoice = await FirstLeasedInvoiceNumberAsync(client, owner.Token);
        var clientSaleId = NewClientSaleId();

        var synced = await SyncAsync(client, owner.Token, Payload(clientSaleId, invoice, stock, 5m, DateTimeOffset.UtcNow, owner.UserId));
        Assert.Equal("SyncedWithWarnings", synced.GetProperty("status").GetString());
        var saleId = synced.GetProperty("saleId").GetGuid();

        var caseId = await FindCaseIdAsync(client, owner.Token, clientSaleId, "StockVariance");
        var detail = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal(5m, detail.GetProperty("printedQuantity").GetDecimal());
        Assert.Equal(3m, detail.GetProperty("consumedQuantity").GetDecimal());
        Assert.Equal(2m, detail.GetProperty("unresolvedQuantity").GetDecimal());
        Assert.Equal(saleId, detail.GetProperty("saleId").GetGuid());
        Assert.Equal(invoice, detail.GetProperty("invoiceNumber").GetString());
        Assert.Equal(["LinkStockCorrection", "Escalate"], Strings(detail.GetProperty("availableActions")));
        var version = detail.GetProperty("version").GetUInt32();

        var acknowledged = await ResolveAsync(client, owner.Token, caseId, version, "AcknowledgeVariance", "Looks fine");
        await AssertProblemAsync(acknowledged, HttpStatusCode.BadRequest, Errors.Reconciliation.ActionNotAllowed.Code);

        Assert.Empty(detail.GetProperty("linkCandidates").EnumerateArray());
        var recount = await CreateAdjustmentAsync(
            client,
            owner.Token,
            stock.BatchId,
            InventoryAdjustmentReason.StockCountCorrection,
            2m,
            "Recounted the shelf");
        // A stock count is not procurement evidence, so the console never offers it.
        Assert.Empty((await GetCaseAsync(client, owner.Token, caseId)).GetProperty("linkCandidates").EnumerateArray());
        var countLinked = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            version,
            "LinkStockCorrection",
            "Recount shows two more",
            recount.Id);
        await AssertProblemAsync(countLinked, HttpStatusCode.BadRequest, Errors.Reconciliation.LinkedAdjustmentInvalid.Code);
        await VoidAdjustmentAsync(client, owner.Token, recount.Id, "A count is not procurement evidence");

        var found = await CreateAdjustmentAsync(
            client,
            owner.Token,
            stock.BatchId,
            InventoryAdjustmentReason.FoundStock,
            2m,
            "Two found in the back room");

        // The console offers exactly what the link accepts: the found stock, never a count.
        var withEvidence = await GetCaseAsync(client, owner.Token, caseId);
        var candidate = Assert.Single(withEvidence.GetProperty("linkCandidates").EnumerateArray());
        Assert.Equal(found.Id, candidate.GetProperty("operationId").GetGuid());
        Assert.Equal("Adjustment", candidate.GetProperty("kind").GetString());
        Assert.Equal(found.Number, candidate.GetProperty("label").GetString());
        Assert.Equal(2m, candidate.GetProperty("quantity").GetDecimal());
        Assert.NotEqual(recount.Id, candidate.GetProperty("operationId").GetGuid());
        // Candidates are detail-only: the list never computes them per row.
        using (var list = await SendAsync(client, HttpMethod.Get, $"{Route}?status=open", owner.Token))
        {
            Assert.DoesNotContain("linkCandidates", await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var linked = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            version,
            "LinkStockCorrection",
            "Found stock covers the shortage",
            found.Id);

        await VerifyShortageResolutionAsync(owner, stock, invoice, caseId, found, linked);
    }

    private async Task VerifyShortageResolutionAsync(
        OwnerContext owner,
        StockContext stock,
        string invoice,
        Guid caseId,
        AdjustmentContext found,
        HttpResponseMessage linked)
    {
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        var resolved = await linked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
        Assert.Equal("LinkStockCorrection", resolved.GetProperty("resolution").GetString());
        Assert.Equal(found.Id, resolved.GetProperty("linkedOperationId").GetGuid());
        Assert.Empty(resolved.GetProperty("availableActions").EnumerateArray());
        var linkEvent = Assert.Single(resolved.GetProperty("events").EnumerateArray());
        Assert.Equal("LinkStockCorrection", linkEvent.GetProperty("action").GetString());
        Assert.Equal("Open", linkEvent.GetProperty("fromStatus").GetString());
        Assert.Equal("Resolved", linkEvent.GetProperty("toStatus").GetString());
        Assert.Equal(owner.UserId, linkEvent.GetProperty("actor").GetProperty("userId").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0m, (await db.InventoryBatches.SingleAsync(b => b.Id == stock.BatchId)).Quantity);
        Assert.Equal(0m, (await db.Inventory.SingleAsync(i => i.ItemId == stock.ItemId)).Quantity);
        var movements = await db.StockTransactions.Where(t => t.InventoryBatchId == stock.BatchId).ToListAsync();
        var original = Assert.Single(movements, t => t.TransactionType == StockTransactionType.Out && t.Quantity == -3m);
        Assert.Equal(invoice, original.ReferenceNumber);
        Assert.Single(
            movements,
            t => t.TransactionType == StockTransactionType.In && t.Quantity == 2m && t.ReferenceNumber == found.Number);
        var catchUp = Assert.Single(movements, t => t.TransactionType == StockTransactionType.Out && t.Quantity == -2m);
        Assert.Equal(invoice, catchUp.ReferenceNumber);
        Assert.Equal(owner.UserId, catchUp.CreatedBy);
        var issue = await db.ReconciliationIssues.SingleAsync(i => i.Id == caseId);
        Assert.Equal(catchUp.Id, issue.ResolutionStockTransactionId);
        Assert.Equal(
            1,
            await db.ReconciliationCaseEvents.CountAsync(e => e.CaseId == caseId && e.Action == ReconciliationAction.LinkStockCorrection));
        Assert.Equal(1, await db.Sales.CountAsync(s => s.InvoiceNumber == invoice));
    }

    // RF5: two reviewers holding the same version — one effect, one conflict, and a resend replays.
    [Fact]
    public async Task ConcurrentResolution_HasOneEffect()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 3m);
        var invoice = await FirstLeasedInvoiceNumberAsync(client, owner.Token);
        var clientSaleId = NewClientSaleId();
        await SyncAsync(client, owner.Token, Payload(clientSaleId, invoice, stock, 5m, DateTimeOffset.UtcNow, owner.UserId));
        var caseId = await FindCaseIdAsync(client, owner.Token, clientSaleId, "StockVariance");
        var version = (await GetCaseAsync(client, owner.Token, caseId)).GetProperty("version").GetUInt32();
        var found = await CreateAdjustmentAsync(
            client,
            owner.Token,
            stock.BatchId,
            InventoryAdjustmentReason.FoundStock,
            2m,
            "Supplier delivered two late");

        using var first = CreateClient();
        using var second = CreateClient();
        var firstOperation = $"resolve-{Guid.NewGuid():N}";
        var secondOperation = $"resolve-{Guid.NewGuid():N}";
        var responses = await Task.WhenAll(
            ResolveAsync(first, owner.Token, caseId, version, "LinkStockCorrection", "Reviewer one", found.Id, firstOperation),
            ResolveAsync(second, owner.Token, caseId, version, "LinkStockCorrection", "Reviewer two", found.Id, secondOperation));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).OrderBy(s => (int)s));
        var winnerIndex = responses[0].StatusCode == HttpStatusCode.OK ? 0 : 1;
        var loser = await responses[1 - winnerIndex].Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(
            loser.GetProperty("title").GetString(),
            new[] { Errors.Reconciliation.CaseVersionConflict.Code, Errors.Reconciliation.CaseAlreadyResolved.Code });
        var winnerBody = await responses[winnerIndex].Content.ReadAsStringAsync();

        var replay = await ResolveAsync(
            client,
            owner.Token,
            caseId,
            version,
            "LinkStockCorrection",
            winnerIndex == 0 ? "Reviewer one" : "Reviewer two",
            found.Id,
            winnerIndex == 0 ? firstOperation : secondOperation);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(winnerBody, await replay.Content.ReadAsStringAsync());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(
            1,
            await db.StockTransactions.CountAsync(
                t => t.InventoryBatchId == stock.BatchId && t.TransactionType == StockTransactionType.Out && t.Quantity == -2m));
        Assert.Equal(0m, (await db.InventoryBatches.SingleAsync(b => b.Id == stock.BatchId)).Quantity);
        Assert.Equal(1, await db.ReconciliationCaseEvents.CountAsync(e => e.CaseId == caseId));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    // RF5: another tenant's case does not exist for the caller.
    [Fact]
    public async Task OtherShop_CannotReadCase()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 3m);
        var invoice = await FirstLeasedInvoiceNumberAsync(client, owner.Token);
        var clientSaleId = NewClientSaleId();
        await SyncAsync(client, owner.Token, Payload(clientSaleId, invoice, stock, 5m, DateTimeOffset.UtcNow, owner.UserId));
        var caseId = await FindCaseIdAsync(client, owner.Token, clientSaleId, "StockVariance");
        var version = (await GetCaseAsync(client, owner.Token, caseId)).GetProperty("version").GetUInt32();

        var intruder = await CreateOwnerAsync(client);

        using var read = await SendAsync(client, HttpMethod.Get, $"{Route}/{caseId}", intruder.Token);
        await AssertProblemAsync(read, HttpStatusCode.NotFound, Errors.Reconciliation.CaseNotFound.Code);
        var resolve = await ResolveAsync(client, intruder.Token, caseId, version, "Escalate", "Not mine to touch");
        await AssertProblemAsync(resolve, HttpStatusCode.NotFound, Errors.Reconciliation.CaseNotFound.Code);
        var page = await ListAsync(client, intruder.Token, "all");
        Assert.DoesNotContain(page.GetProperty("items").EnumerateArray(), i => i.GetProperty("caseId").GetGuid() == caseId);
        Assert.Equal(0, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, page.GetProperty("unresolvedCount").GetInt32());

        var unchanged = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal("Open", unchanged.GetProperty("status").GetString());
        Assert.Equal(version, unchanged.GetProperty("version").GetUInt32());
    }

    // A person id the client asserts is named only through a membership in the case's shop.
    [Fact]
    public async Task ForeignAssertedIssuer_IsNotNamed()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 1m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var staff = await AddStaffAsync(client, owner);
        var foreign = await CreateOwnerAsync(client);

        var clientSaleId = NewClientSaleId();
        await SyncAsync(client, staff.Token, Payload(clientSaleId, InvoiceAt(lease, 0), stock, 2m, DateTimeOffset.UtcNow, foreign.UserId));

        string foreignEmail, foreignPhone;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            foreignPhone = "+919876501234";
            await db.Users.IgnoreQueryFilters().Where(u => u.Id == foreign.UserId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.PhoneNumber, foreignPhone));
            foreignEmail = (await db.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == foreign.UserId)).Email!;
        }

        var page = await ListAsync(client, staff.Token, "open");
        var summary = page.GetProperty("items").EnumerateArray().First(i => i.GetProperty("clientSaleId").GetString() == clientSaleId);
        var caseId = summary.GetProperty("caseId").GetGuid();

        using var response = await SendAsync(client, HttpMethod.Get, $"{Route}/{caseId}", staff.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Olive Owner", raw);
        Assert.DoesNotContain(foreignEmail, raw);
        Assert.DoesNotContain(foreignPhone, raw);

        var detail = JsonElement.Parse(raw);
        var submission = detail.GetProperty("submission");
        Assert.Equal(foreign.UserId, submission.GetProperty("assertedIssuer").GetProperty("userId").GetGuid());
        Assert.Equal(string.Empty, submission.GetProperty("assertedIssuer").GetProperty("displayName").GetString());
        Assert.Equal("Sam Staff", submission.GetProperty("submittedBy").GetProperty("displayName").GetString());
        Assert.Equal("Sam Staff", detail.GetProperty("createdBy").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task Staff_CanEscalateOwnCase_ButNotAcknowledge()
    {
        using var client = CreateClient();
        var owner = await CreateOwnerAsync(client);
        var stock = await AddInventoryAsync(client, owner.Token, 1m);
        var lease = await ReserveInvoiceLeaseAsync(client, owner.Token);
        var staff = await AddStaffAsync(client, owner);

        var staffSaleId = NewClientSaleId();
        var staffSync = await SyncAsync(
            client,
            staff.Token,
            Payload(staffSaleId, InvoiceAt(lease, 0), stock, 2m, DateTimeOffset.UtcNow, staff.UserId));
        Assert.Equal("SyncedWithWarnings", staffSync.GetProperty("status").GetString());
        var ownerSaleId = NewClientSaleId();
        await SyncAsync(client, owner.Token, Payload(ownerSaleId, InvoiceAt(lease, 1), stock, 1m, DateTimeOffset.UtcNow, owner.UserId));

        var staffPage = await ListAsync(client, staff.Token, "open");
        var staffCase = Assert.Single(staffPage.GetProperty("items").EnumerateArray());
        Assert.Equal(staffSaleId, staffCase.GetProperty("clientSaleId").GetString());
        Assert.Equal(staff.UserId, staffCase.GetProperty("createdBy").GetProperty("userId").GetGuid());
        Assert.Equal(1, staffPage.GetProperty("unresolvedCount").GetInt32());
        var ownerPage = await ListAsync(client, owner.Token, "open");
        Assert.Equal(2, ownerPage.GetProperty("totalCount").GetInt32());
        var ownerCaseId = ownerPage.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("clientSaleId").GetString() == ownerSaleId)
            .GetProperty("caseId").GetGuid();

        using var othersCase = await SendAsync(client, HttpMethod.Get, $"{Route}/{ownerCaseId}", staff.Token);
        await AssertProblemAsync(othersCase, HttpStatusCode.NotFound, Errors.Reconciliation.CaseNotFound.Code);

        var caseId = staffCase.GetProperty("caseId").GetGuid();
        var detail = await GetCaseAsync(client, staff.Token, caseId);
        Assert.Equal(["Escalate"], Strings(detail.GetProperty("availableActions")));
        var version = detail.GetProperty("version").GetUInt32();

        var acknowledged = await ResolveAsync(client, staff.Token, caseId, version, "AcknowledgeVariance", "It is fine");
        await AssertProblemAsync(acknowledged, HttpStatusCode.Forbidden, Errors.Reconciliation.ActionForbidden.Code);

        var escalated = await ResolveAsync(client, staff.Token, caseId, version, "Escalate", "Needs the owner");
        Assert.Equal(HttpStatusCode.OK, escalated.StatusCode);
        var body = await escalated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Escalated", body.GetProperty("status").GetString());
        Assert.Empty(body.GetProperty("availableActions").EnumerateArray());
        Assert.NotEqual(version, body.GetProperty("version").GetUInt32());

        var afterStaff = await ListAsync(client, staff.Token, "open");
        Assert.Equal(1, afterStaff.GetProperty("unresolvedCount").GetInt32());
        Assert.Equal("Escalated", Assert.Single(afterStaff.GetProperty("items").EnumerateArray()).GetProperty("status").GetString());
        Assert.Single((await ListAsync(client, staff.Token, "escalated")).GetProperty("items").EnumerateArray());
        Assert.Equal(2, (await ListAsync(client, owner.Token, "open")).GetProperty("unresolvedCount").GetInt32());
        var ownerView = await GetCaseAsync(client, owner.Token, caseId);
        Assert.Equal(["LinkStockCorrection"], Strings(ownerView.GetProperty("availableActions")));
        // The committed answer carries the version the next resolution must present.
        Assert.Equal(body.GetProperty("version").GetUInt32(), ownerView.GetProperty("version").GetUInt32());
        var trail = Assert.Single(ownerView.GetProperty("events").EnumerateArray());
        Assert.Equal("Escalate", trail.GetProperty("action").GetString());
        Assert.Equal("Sam Staff", trail.GetProperty("actor").GetProperty("displayName").GetString());
    }
}
