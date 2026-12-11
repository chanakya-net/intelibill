using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Intelibill.Application.Common.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class SalesOfflineSyncTests(PostgreSqlTestFixture fixture) : SalesControllerTestBase(fixture)
{
    [Fact]
    public async Task StreamOfflineSnapshot_AsOwner_ReturnsNdjson_EndsWithComplete_AndFiltersInactive()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var barcode = UniqueBarcode();
        var batch1 = await AddInventoryAsync(client, ownerToken, barcode, "BATCH-001", 10m);
        var batch1Id = batch1.GetProperty("inventoryBatchId").GetGuid();

        var batch2 = await AddInventoryAsync(client, ownerToken, barcode, "BATCH-002", 5m);
        var batch2Id = batch2.GetProperty("inventoryBatchId").GetGuid();
        await VoidBatchDirectlyAsync(ownerToken, batch2Id);

        await AddCustomerAsync(client, ownerToken, "Active Customer", $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}", true);
        await AddCustomerAsync(
            client,
            ownerToken,
            "Inactive Customer",
            $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
            false);

        await CreateDiscountRuleAsync(client, ownerToken, inventoryBatchId: batch1Id);
        var disabledRuleId = await CreateDiscountRuleAsync(client, ownerToken);
        await DisableDiscountRuleAsync(client, ownerToken, disabledRuleId);

        await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-1");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales/offline-snapshot/stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson; charset=utf-8", response.Content.Headers.ContentType?.ToString());

        var lines = await ReadNdjsonAsync(response);
        Assert.True(lines.Count > 0);

        var first = lines[0];
        Assert.Equal("metadata", first.GetProperty("type").GetString());
        var snapshotId = first.GetProperty("metadata").GetProperty("snapshotId").GetGuid();
        Assert.NotEqual(Guid.Empty, snapshotId);
        Assert.Equal(shopId, first.GetProperty("metadata").GetProperty("shopId").GetGuid());

        Assert.Equal("complete", lines[^1].GetProperty("type").GetString());
        Assert.Equal(snapshotId, lines[^1].GetProperty("complete").GetProperty("snapshotId").GetGuid());

        var batchIds = lines
            .Where(l => l.GetProperty("type").GetString() == "batch")
            .Select(l => l.GetProperty("batch").GetProperty("batchId").GetGuid())
            .ToList();

        Assert.Contains(batch1Id, batchIds);
        Assert.DoesNotContain(batch2Id, batchIds);

        var customerNames = lines
            .Where(l => l.GetProperty("type").GetString() == "customer")
            .Select(l => l.GetProperty("customer").GetProperty("name").GetString())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();

        Assert.Contains("Active Customer", customerNames);
        Assert.DoesNotContain("Inactive Customer", customerNames);

        Assert.DoesNotContain(lines, l => l.GetProperty("type").GetString() == "error");
    }

    /// <summary>
    /// Access ends at the session layer now: the token carries a shop scope that is re-checked
    /// against the live membership on every request, so a removed member is rejected before the
    /// handler runs rather than refused by it.
    /// </summary>
    [Fact]
    public async Task StreamOfflineSnapshot_WhenMembershipRemoved_SessionIsRejected()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var (memberUserId, email, password) = await AddShopUserAsync(client, ownerToken, shopId);
        var memberToken = await LoginAsync(client, email, password);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var memberships = await db.ShopMemberships
                .Where(sm => sm.UserId == memberUserId && sm.ShopId == shopId)
                .ToListAsync();
            db.ShopMemberships.RemoveRange(memberships);
            await db.SaveChangesAsync();
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales/offline-snapshot/stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task StreamOfflineSnapshot_LargeShop_FlushesMetadataEarly()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        await AddInventoryBatchAsync(client, ownerToken, 60);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sales/offline-snapshot/stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var firstLine = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(string.IsNullOrWhiteSpace(firstLine));
        using var doc = JsonDocument.Parse(firstLine!);
        Assert.Equal("metadata", doc.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task OfflineSync_HappyPath_CreatesSaleWithFrozenValues()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var itemId = inboundBody.GetProperty("itemId").GetGuid();
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var leaseBody = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-1");
        var prefix = leaseBody.GetProperty("prefix").GetString()!;
        var padding = leaseBody.GetProperty("numberPadding").GetInt32();
        var startNumber = leaseBody.GetProperty("rangeStart").GetInt32();
        var invoiceNumber = FormatInvoiceNumber(prefix, startNumber, padding);

        // Issued after the range was reserved: an earlier claim is held as IssueTimeBeforeLease.
        var soldAt = DateTimeOffset.UtcNow;
        var clientSaleId = $"offline-{Guid.NewGuid():N}";

        using var syncRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        syncRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        syncRequest.Content = JsonContent.Create(new
        {
            deviceId = "device-1",
            sales = new[]
            {
                new
                {
                    clientSaleId,
                    invoiceNumber,
                    soldAt,
                    paymentMethod = (int)PaymentMethod.Cash,
                    paidAmount = 236m,
                    dueAmount = 0m,
                    subtotalBeforeDiscount = 200m,
                    totalBeforeDiscount = 236m,
                    totalDiscountAmount = 0m,
                    totalTaxAmount = 36m,
                    totalAmount = 236m,
                    saleDiscountOverrideType = (int)InstantDiscountType.None,
                    saleDiscountOverrideValue = 0m,
                    calculationVersion = 1,
                    issuedByUserId = OfflineIssuer.Of(ownerToken),
                    items = new[]
                    {
                        new
                        {
                            barcode,
                            batchNumber = "B-001",
                            itemName = "Test Item",
                            hsnCode = "1006",
                            quantity = 2m,
                            costPrice = 80m,
                            salesPrice = 100m,
                            mrp = 120m,
                            taxRatePercent = 18m,
                            isPriceIncludingTax = false,
                            inventoryBatchId = batchId,
                            preTaxAmountBeforeDiscount = 200m,
                            itemDiscountAmount = 0m,
                            saleDiscountAmount = 0m,
                            taxableAmount = 200m,
                            taxAmount = 36m,
                            totalAmount = 236m,
                            itemDiscountOverrideType = (int)InstantDiscountType.None,
                            itemDiscountOverrideValue = 0m,
                        },
                    },
                },
            },
        });

        var response = await client.SendAsync(syncRequest);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var result = body.GetProperty("results").EnumerateArray().Single();
        Assert.Equal(clientSaleId, result.GetProperty("clientSaleId").GetString());
        Assert.Equal("created", result.GetProperty("status").GetString());
        var saleId = result.GetProperty("saleId").GetGuid();
        Assert.NotEqual(Guid.Empty, saleId);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var sale = await db.Sales.Include(s => s.Items).FirstOrDefaultAsync(s => s.Id == saleId);
        Assert.NotNull(sale);
        Assert.Equal(invoiceNumber, sale!.InvoiceNumber);
        Assert.Equal(236m, sale.TotalAmount);
        Assert.Equal(SaleSource.Offline, sale.Source);
        Assert.Equal("device-1", sale.DeviceId);
        Assert.Equal(clientSaleId, sale.ClientSaleId);
        Assert.NotNull(sale.SyncedAt);
        Assert.Single(sale.Items);
        Assert.Equal(236m, sale.Items[0].TotalAmount);

        // The envelope was stored first and linked once posted; the lease records who reserved it and from which sign-in.
        var leaseId = leaseBody.GetProperty("leaseId").GetGuid();
        var ownerJwt = new JwtSecurityTokenHandler().ReadJwtToken(ownerToken);
        var ownerId = Guid.Parse(ownerJwt.Claims.Single(c => c.Type == JwtRegisteredClaimNames.Sub).Value);
        var lease = await db.InvoiceLeases.SingleAsync(l => l.Id == leaseId);
        Assert.Equal(ownerId, lease.ReservedByUserId);
        Assert.Equal(Guid.Parse(ownerJwt.Claims.Single(c => c.Type == "sid").Value), lease.ReservedBySessionId);
        var envelope = await db.OfflineSubmissions.SingleAsync(s => s.ClientSaleId == clientSaleId);
        Assert.Equal(saleId, envelope.SaleId);
        Assert.Equal(sale.RequestHash, envelope.PayloadHash);
        Assert.Equal(leaseId, envelope.OriginalLeaseId);
        Assert.Equal(ownerId, envelope.SubmittedByUserId);
        Assert.Equal(ownerId, envelope.AssertedIssuerUserId);
        Assert.Equal(ownerId, envelope.AttributableUserId);
        var frozen = JsonSerializer.Deserialize<Intelibill.Application.Features.Sales.Commands.SyncOfflineSales.OfflineSaleSyncCommand>(
            envelope.PayloadJson,
            EnvelopeJsonOptions)!;
        Assert.Equal(invoiceNumber, frozen.InvoiceNumber);
        Assert.Equal(soldAt, frozen.SoldAt);
        Assert.Equal(236m, frozen.TotalAmount);
        Assert.Equal(batchId, Assert.Single(frozen.Items).InventoryBatchId);

        var batch = await db.InventoryBatches.FirstOrDefaultAsync(b => b.Id == batchId);
        Assert.NotNull(batch);
        Assert.Equal(8m, batch!.Quantity);

        var inventory = await db.Inventory.FirstOrDefaultAsync(i => i.ItemId == itemId);
        Assert.NotNull(inventory);
        Assert.Equal(8m, inventory!.Quantity);
    }

    [Fact]
    public async Task OfflineSync_DuplicateRequest_ReturnsExistingSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 5m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        var leaseBody = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-1");
        var prefix = leaseBody.GetProperty("prefix").GetString()!;
        var padding = leaseBody.GetProperty("numberPadding").GetInt32();
        var startNumber = leaseBody.GetProperty("rangeStart").GetInt32();
        var invoiceNumber = FormatInvoiceNumber(prefix, startNumber, padding);

        var clientSaleId = $"offline-{Guid.NewGuid():N}";
        var soldAt = DateTimeOffset.UtcNow;

        var payload = new
        {
            deviceId = "device-1",
            sales = new[]
            {
                new
                {
                    clientSaleId,
                    invoiceNumber,
                    soldAt,
                    paymentMethod = (int)PaymentMethod.Cash,
                    paidAmount = 118m,
                    dueAmount = 0m,
                    subtotalBeforeDiscount = 100m,
                    totalBeforeDiscount = 118m,
                    totalDiscountAmount = 0m,
                    totalTaxAmount = 18m,
                    totalAmount = 118m,
                    saleDiscountOverrideType = (int)InstantDiscountType.None,
                    saleDiscountOverrideValue = 0m,
                    calculationVersion = 1,
                    issuedByUserId = OfflineIssuer.Of(ownerToken),
                    items = new[]
                    {
                        new
                        {
                            barcode,
                            batchNumber = "B-001",
                            itemName = "Test Item",
                            quantity = 1m,
                            costPrice = 80m,
                            salesPrice = 100m,
                            mrp = 120m,
                            taxRatePercent = 18m,
                            isPriceIncludingTax = false,
                            inventoryBatchId = batchId,
                            preTaxAmountBeforeDiscount = 100m,
                            itemDiscountAmount = 0m,
                            saleDiscountAmount = 0m,
                            taxableAmount = 100m,
                            taxAmount = 18m,
                            totalAmount = 118m,
                            itemDiscountOverrideType = (int)InstantDiscountType.None,
                            itemDiscountOverrideValue = 0m,
                        },
                    },
                },
            },
        };

        using var syncRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        syncRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        syncRequest.Content = JsonContent.Create(payload);

        var firstResponse = await client.SendAsync(syncRequest);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        var firstBody = await firstResponse.Content.ReadFromJsonAsync<JsonElement>();
        var firstSaleId = firstBody.GetProperty("results").EnumerateArray().Single().GetProperty("saleId").GetGuid();

        using var replayRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        replayRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        replayRequest.Content = JsonContent.Create(payload);

        var replayResponse = await client.SendAsync(replayRequest);
        Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
        var replayBody = await replayResponse.Content.ReadFromJsonAsync<JsonElement>();
        var replayResult = replayBody.GetProperty("results").EnumerateArray().Single();
        Assert.Equal(firstSaleId, replayResult.GetProperty("saleId").GetGuid());
        Assert.Equal("duplicate", replayResult.GetProperty("status").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var saleCount = await db.Sales.CountAsync(s => s.ClientSaleId == clientSaleId);
        Assert.Equal(1, saleCount);

        var batch = await db.InventoryBatches.FirstOrDefaultAsync(b => b.Id == batchId);
        Assert.NotNull(batch);
        Assert.Equal(4m, batch!.Quantity);
    }

    /// <summary>
    /// As with the snapshot stream, a removed membership invalidates the shop-scoped session, so
    /// the request never reaches the sync handler.
    /// </summary>
    [Fact]
    public async Task OfflineSync_WhenMembershipMissing_SessionIsRejected()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var (memberUserId, email, password) = await AddShopUserAsync(client, ownerToken, shopId);
        var memberToken = await LoginAsync(client, email, password);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var memberships = await db.ShopMemberships
                .Where(sm => sm.UserId == memberUserId && sm.ShopId == shopId)
                .ToListAsync();
            db.ShopMemberships.RemoveRange(memberships);
            await db.SaveChangesAsync();
        }

        using var syncRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        syncRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
        syncRequest.Content = JsonContent.Create(new
        {
            deviceId = "device-1",
            sales = new[]
            {
                new
                {
                    clientSaleId = $"offline-{Guid.NewGuid():N}",
                    invoiceNumber = "INV-TEST-0001",
                    soldAt = DateTimeOffset.UtcNow,
                    paymentMethod = (int)PaymentMethod.Cash,
                    paidAmount = 118m,
                    dueAmount = 0m,
                    subtotalBeforeDiscount = 100m,
                    totalBeforeDiscount = 118m,
                    totalDiscountAmount = 0m,
                    totalTaxAmount = 18m,
                    totalAmount = 118m,
                    saleDiscountOverrideType = (int)InstantDiscountType.None,
                    saleDiscountOverrideValue = 0m,
                    calculationVersion = 1,
                    issuedByUserId = OfflineIssuer.Of(memberToken),
                    items = new[]
                    {
                        new
                        {
                            barcode = "BC-001",
                            batchNumber = "B-001",
                            itemName = "Test Item",
                            quantity = 1m,
                            costPrice = 80m,
                            salesPrice = 100m,
                            mrp = 120m,
                            taxRatePercent = 18m,
                            isPriceIncludingTax = false,
                            inventoryBatchId = Guid.NewGuid(),
                            preTaxAmountBeforeDiscount = 100m,
                            itemDiscountAmount = 0m,
                            saleDiscountAmount = 0m,
                            taxableAmount = 100m,
                            taxAmount = 18m,
                            totalAmount = 118m,
                            itemDiscountOverrideType = (int)InstantDiscountType.None,
                            itemDiscountOverrideValue = 0m,
                        },
                    },
                },
            },
        });

        var response = await client.SendAsync(syncRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task OfflineSync_WhenBatchLimitExceeded_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var sales = Enumerable.Range(0, 51)
            .Select(i => new
            {
                clientSaleId = $"offline-{i}-{Guid.NewGuid():N}",
                invoiceNumber = $"INV-TEST-{i:0000}",
                soldAt = DateTimeOffset.UtcNow,
                paymentMethod = (int)PaymentMethod.Cash,
                paidAmount = 118m,
                dueAmount = 0m,
                subtotalBeforeDiscount = 100m,
                totalBeforeDiscount = 118m,
                totalDiscountAmount = 0m,
                totalTaxAmount = 18m,
                totalAmount = 118m,
                saleDiscountOverrideType = (int)InstantDiscountType.None,
                saleDiscountOverrideValue = 0m,
                items = new[]
                {
                    new
                    {
                        barcode = "BC-001",
                        batchNumber = "B-001",
                        itemName = "Test Item",
                        quantity = 1m,
                        costPrice = 80m,
                        salesPrice = 100m,
                        mrp = 120m,
                        taxRatePercent = 18m,
                        isPriceIncludingTax = false,
                        inventoryBatchId = Guid.NewGuid(),
                        preTaxAmountBeforeDiscount = 100m,
                        itemDiscountAmount = 0m,
                        saleDiscountAmount = 0m,
                        taxableAmount = 100m,
                        taxAmount = 18m,
                        totalAmount = 118m,
                        itemDiscountOverrideType = (int)InstantDiscountType.None,
                        itemDiscountOverrideValue = 0m,
                    },
                },
            })
            .ToList();

        using var syncRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        syncRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        syncRequest.Content = JsonContent.Create(new
        {
            deviceId = "device-1",
            sales,
        });

        var response = await client.SendAsync(syncRequest);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task OfflineSync_WhenHeaderDisagreesWithLines_HoldsForReviewWithoutPosting()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var itemId = inbound.GetProperty("itemId").GetGuid();
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();
        var invoiceNumber = await FirstLeasedInvoiceNumberAsync(client, ownerToken, "device-1");
        var clientSaleId = $"offline-{Guid.NewGuid():N}";

        var payload = OfflineSalePayload(
            clientSaleId,
            invoiceNumber,
            barcode,
            batchId,
            calculationVersion: 1,
            totalAmount: 1m,
            totalTaxAmount: 0m,
            subtotalBeforeDiscount: 1m);
        var result = await PostOfflineSaleAsync(client, ownerToken, payload);

        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("saleId").ValueKind);
        Assert.Equal(Errors.Sale.OfflineArithmeticMismatch.Code, result.GetProperty("errors")[0].GetProperty("code").GetString());
        var total = result.GetProperty("mismatches").EnumerateArray().Single(m => m.GetProperty("path").GetString() == "totalAmount");
        Assert.Equal(1m, total.GetProperty("supplied").GetDecimal());
        Assert.Equal(118m, total.GetProperty("expected").GetDecimal());
        Assert.Equal("amount_mismatch", total.GetProperty("code").GetString());
        var caseId = result.GetProperty("reviewCaseId").GetGuid();
        var resent = await PostOfflineSaleAsync(client, ownerToken, payload);
        Assert.Equal("NeedsReview", resent.GetProperty("status").GetString());
        Assert.Equal(caseId, resent.GetProperty("reviewCaseId").GetGuid());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Sales.AnyAsync(s => s.ClientSaleId == clientSaleId));
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(b => b.Id == batchId)).Quantity);
        Assert.Equal(10m, (await db.Inventory.SingleAsync(i => i.ItemId == itemId)).Quantity);
        Assert.False(
            await db.StockTransactions.AnyAsync(t => t.InventoryBatchId == batchId && t.TransactionType == StockTransactionType.Out));
        var shopId = Guid.Parse(
            new JwtSecurityTokenHandler().ReadJwtToken(ownerToken).Claims.Single(c => c.Type == "active_shop_id").Value);
        Assert.False(await db.CustomerLedgerEntries.AnyAsync(e => e.ShopId == shopId));
        var issue = await db.ReconciliationIssues.SingleAsync(i => i.ClientSaleId == clientSaleId);
        Assert.Equal(caseId, issue.Id);
        Assert.Equal(ReconciliationIssueType.ArithmeticConflict, issue.IssueType);
        Assert.Null(issue.SaleId);
        Assert.Contains("totalAmount supplied 1.00 expected 118.00", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OfflineSync_Version1_PreservesFrozenAmountsAfterCatalogPriceChange()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();
        var invoiceNumber = await FirstLeasedInvoiceNumberAsync(client, ownerToken, "device-1");
        await RepriceBatchAsync(client, ownerToken, batchId, salesPrice: 200m, mrp: 250m);
        var clientSaleId = $"offline-{Guid.NewGuid():N}";

        var result = await PostOfflineSaleAsync(
            client,
            ownerToken,
            OfflineSalePayload(clientSaleId, invoiceNumber, barcode, batchId, calculationVersion: 1));

        Assert.Equal("SyncedWithWarnings", result.GetProperty("status").GetString());
        Assert.Empty(result.GetProperty("mismatches").EnumerateArray());
        Assert.Contains(
            result.GetProperty("warnings").EnumerateArray(),
            w => w.GetString()!.Contains("current 200", StringComparison.Ordinal));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.ClientSaleId == clientSaleId);
        Assert.Equal(118m, sale.TotalAmount);
        Assert.Equal(18m, sale.TotalTaxAmount);
        Assert.Equal(100m, sale.Items[0].SalesPrice);
        Assert.Equal(118m, sale.Items[0].TotalAmount);
        Assert.Contains(
            await db.ReconciliationIssues.Where(i => i.ClientSaleId == clientSaleId).ToListAsync(),
            i => i.IssueType == ReconciliationIssueType.PricingVariance);
    }

    [Fact]
    public async Task OfflineSync_WhenCalculationVersionUnknown_HoldsForReviewWithoutPosting()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();
        var invoiceNumber = await FirstLeasedInvoiceNumberAsync(client, ownerToken, "device-1");
        var clientSaleId = $"offline-{Guid.NewGuid():N}";

        var result = await PostOfflineSaleAsync(
            client,
            ownerToken,
            OfflineSalePayload(clientSaleId, invoiceNumber, barcode, batchId, calculationVersion: 9));

        Assert.Equal("NeedsReview", result.GetProperty("status").GetString());
        Assert.Equal(
            Errors.Sale.OfflineCalculationVersionUnsupported.Code,
            result.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal("calculationVersion", result.GetProperty("mismatches")[0].GetProperty("path").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Sales.AnyAsync(s => s.ClientSaleId == clientSaleId));
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(b => b.Id == batchId)).Quantity);
    }
}
