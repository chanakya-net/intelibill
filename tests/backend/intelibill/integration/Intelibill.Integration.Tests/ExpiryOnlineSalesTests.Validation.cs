using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Expiry;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Expiry;
using Intelibill.Infrastructure.Services.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Integration.Tests;

public sealed partial class ExpiryOnlineSalesTests
{
    [Fact]
    public async Task BatchDirectory_FiltersBeforePagingAndKeepsReceiptAndSellability()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var oldest = await Receive(client, barcode, new(2020, 1, 1), "lot%older");
        var middle = await Receive(client, barcode, null, "lotXmiddle");
        var newest = await Receive(client, barcode, null, "lot_newest");
        await Policy(client, "Block");

        const string endpoint = "/api/inventory/batches/page";
        var first = await client.GetFromJsonAsync<JsonElement>($"{endpoint}?pageSize=2");
        Assert.Equal(3, first.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, first.GetProperty("pageSize").GetInt32());
        Assert.Equal(new[] { newest, middle }, first.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()));

        var second = await client.GetFromJsonAsync<JsonElement>($"{endpoint}?pageSize=2&pageNumber=2");
        Assert.Equal(2, second.GetProperty("pageNumber").GetInt32());
        Assert.Equal(oldest, Assert.Single(second.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        var search = await client.GetFromJsonAsync<JsonElement>($"{endpoint}?pageSize=1&search=LOT%25");
        Assert.Equal(1, search.GetProperty("totalCount").GetInt32());
        var matching = Assert.Single(search.GetProperty("items").EnumerateArray());
        Assert.Equal(oldest, matching.GetProperty("id").GetGuid());
        Assert.NotEqual(Guid.Empty, matching.GetProperty("receiptValueId").GetGuid());
        Assert.Equal(0m, matching.GetProperty("availableQuantity").GetDecimal());

        var details = await client.GetFromJsonAsync<JsonElement>($"{endpoint}?pageSize=1&batchId={middle}");
        Assert.Equal(1, details.GetProperty("totalCount").GetInt32());
        Assert.Equal(middle, Assert.Single(details.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

        var empty = await client.GetFromJsonAsync<JsonElement>($"{endpoint}?status=voided&search={barcode}");
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
        Assert.Empty(empty.GetProperty("items").EnumerateArray());

        var beforeReceipt = await client.GetFromJsonAsync<JsonElement>($"{endpoint}?to=2000-01-01T00%3A00%3A00Z");
        Assert.Equal(0, beforeReceipt.GetProperty("totalCount").GetInt32());

        using var invalidStatus = await client.GetAsync($"{endpoint}?status=unknown");
        Assert.Equal(HttpStatusCode.BadRequest, invalidStatus.StatusCode);
    }

    [Fact]
    public async Task ExpiryBoundary_UsesShopBusinessDateAcrossBarcodeSearchPreviewAndPost()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2026, 10, 21));
        await Policy(client, "Block");
        foreach (var route in new[] {
            $"/api/inventory/batches/available?barcode={barcode}",
            $"/api/inventory/batches/available?searchTerm={barcode}",
            $"/api/sales/sellables?barcode={barcode}",
            $"/api/sales/sellables?searchTerm={barcode}" })
        {
            Assert.Single((await client.GetFromJsonAsync<JsonElement>(route)).EnumerateArray());
        }

        using var previewBefore = await client.PostAsJsonAsync(
            "/api/sales/preview",
            new { saleDiscount = new { type = "None", value = 0 }, items = new[] { Line(batch, barcode) } });
        Assert.True(previewBefore.IsSuccessStatusCode, await previewBefore.Content.ReadAsStringAsync());
        Assert.True(
            (await previewBefore.Content.ReadFromJsonAsync<JsonElement>()).GetProperty(
                "expiryDecisions")[0].GetProperty("decision").GetProperty("allowed").GetBoolean());
        using var first = await client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        _time.Now = _time.Now.AddSeconds(1);
        foreach (var route in new[] {
            $"/api/inventory/batches/available?barcode={barcode}",
            $"/api/inventory/batches/available?searchTerm={barcode}",
            $"/api/sales/sellables?barcode={barcode}",
            $"/api/sales/sellables?searchTerm={barcode}" })
        {
            Assert.Empty((await client.GetFromJsonAsync<JsonElement>(route)).EnumerateArray());
        }

        var diagnostic = await client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/batches/available?barcode={barcode}&includeUnavailable=true");
        Assert.Equal(0m, diagnostic[0].GetProperty("availableQuantity").GetDecimal());
        Assert.Equal("Expiry.Expired", diagnostic[0].GetProperty("sellability").GetProperty("reasonCode").GetString());
        var administrative = await client.GetFromJsonAsync<JsonElement>("/api/inventory/batches");
        var administrativeBatch = administrative.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == batch);
        Assert.Equal(9m, administrativeBatch.GetProperty("quantity").GetDecimal());
        Assert.Equal(0m, administrativeBatch.GetProperty("availableQuantity").GetDecimal());
        using var previewAfter = await client.PostAsJsonAsync(
            "/api/sales/preview",
            new { saleDiscount = new { type = "None", value = 0 }, items = new[] { Line(batch, barcode) } });
        Assert.False(
            (await previewAfter.Content.ReadFromJsonAsync<JsonElement>()).GetProperty(
                "expiryDecisions")[0].GetProperty("decision").GetProperty("allowed").GetBoolean());
        var before = await Facts(seed.Shop, batch);
        using var refused = await client.PostAsJsonAsync("/api/sales", Sale(batch, barcode));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Expiry.Expired", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(before, await Facts(seed.Shop, batch));
    }
    [Theory]
    [InlineData("Block", false, "Expiry.Expired")]
    [InlineData("Ignore", true, "Expiry.RequiredDateMissing")]
    [InlineData("Warn", false, "Expiry.OverrideDisabled")]
    public async Task DirectBatchId_HardBlockCannotBeOverriddenAndHasNoPartialEffects(string mode, bool required, string error)
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, required ? null : new DateOnly(2020, 1, 1));
        await Policy(client, mode, required);
        var before = await Facts(seed.Shop, batch);
        using var result = await client.PostAsJsonAsync(
            "/api/sales",
            Sale(
                batch,
                barcode,
                approvals: new[] { new {
                    inventoryBatchId = batch,
                    quantity = 1,
                    batchVersion = 1,
                    policyVersion = 2,
                    catalogVersion = 2,
                    reason = "forged permission",
                    actorUserId = seed.Actor,
                    approved = true } }));
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Equal(error, (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(before, await Facts(seed.Shop, batch));
    }
    [Fact]
    public async Task WarningOverride_ExactSummedBindingAndPersistedActorReasonAndReplay()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, new(2020, 1, 1));
        await Policy(client, "Warn", overrides: true);
        var diagnostic = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/batches/available?barcode={barcode}");
        var version = diagnostic[0].GetProperty("version").GetUInt32();
        Assert.True(diagnostic[0].GetProperty("sellability").GetProperty("requiresApproval").GetBoolean());
        var picker = await client.GetFromJsonAsync<JsonElement>($"/api/sales/sellables?barcode={barcode}");
        Assert.True(picker[0].GetProperty("sellability").GetProperty("requiresApproval").GetBoolean());
        var approval = new ExpiryApprovalRequest(batch, 2, version, 2, 2, "Owner inspected exact lot");
        var before = await Facts(seed.Shop, batch);
        using var unapproved = await client.PostAsJsonAsync("/api/sales", Sale(batch, barcode, duplicate: 2));
        Assert.Equal(HttpStatusCode.Conflict, unapproved.StatusCode);
        Assert.Contains("Expiry.ApprovalRequired", await unapproved.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(before, await Facts(seed.Shop, batch));
        foreach (var bad in new[] {
            new[] { approval with { Quantity = 1 } },
            new[] { approval with { BatchVersion = 0 } },
            new[] { approval with { PolicyVersion = 1 } },
            new[] { approval with { CatalogVersion = 1 } },
            new[] { approval with { Reason = " " } },
            new[] { approval, approval },
            new[] {
            approval with {
            InventoryBatchId = Guid.NewGuid() } } })
        {
            using var refused = await client.PostAsJsonAsync("/api/sales", Sale(batch, barcode, approvals: bad, duplicate: 2));
            Assert.False(refused.IsSuccessStatusCode);
            Assert.Equal(before, await Facts(seed.Shop, batch));
        }
        // A separate valid Staff session cannot turn a client assertion into approval authority.
        using var staffClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var staffEmail = $"expiry-staff-{Guid.NewGuid():N}@example.test";
        using var staffSeedRequest = new HttpRequestMessage(HttpMethod.Post, "/api/users")
        {
            Content = JsonContent.Create(new
            {
                email = staffEmail,
                password = "Pass123!Aa",
                firstName = "Expiry",
                lastName = "Staff",
                phoneNumber = (string?)null,
                role = "Staff",
                shopIds = new[] { seed.Shop },
            })
        };
        using var staffSeed = await staffClient.SeedVerifiedStaffAsync(staffSeedRequest);
        var staffId = (await staffSeed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetGuid();
        await LoginAgain(staffClient, staffId, seed.Shop);
        var forged = JsonSerializer.SerializeToNode(Sale(batch, barcode, approvals: new[] { approval }, duplicate: 2))!;
        forged["expiryApprovals"]![0]!["approved"] = true;
        forged["expiryApprovals"]![0]!["actorUserId"] = seed.Actor;
        using var staff = await staffClient.PostAsJsonAsync("/api/sales", forged);
        Assert.Equal(HttpStatusCode.Forbidden, staff.StatusCode);
        Assert.Equal(before, await Facts(seed.Shop, batch));
        await VerifyWarningOverrideAsync(seed, client, barcode, batch, approval);
    }

    private async Task VerifyWarningOverrideAsync(
        (HttpClient Client, Guid Shop, Guid Actor) seed,
        HttpClient client,
        string barcode,
        Guid batch,
        ExpiryApprovalRequest approval)
    {
        var key = Guid.NewGuid().ToString();
        var payload = Sale(batch, barcode, key, new[] { approval }, 2);
        using var posted = await client.PostAsJsonAsync("/api/sales", payload);
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var body = await posted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("expiryDecisions").GetArrayLength());
        Assert.All(
            body.GetProperty("expiryDecisions").EnumerateArray(),
            x =>
            {
                Assert.Equal(seed.Actor, x.GetProperty("approvedBy").GetGuid());
                Assert.Equal(approval.Reason, x.GetProperty("approvalReason").GetString());
            });
        await Policy(client, "Block", expected: 2);
        using var replay = await client.PostAsJsonAsync("/api/sales", payload);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(
            body.GetProperty("saleId").GetGuid(),
            (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid());
        Assert.Equal(8m, (await Facts(seed.Shop, batch)).Quantity);
        using var persistedScope = _factory.Services.CreateScope();
        var db = persistedScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.SingleAsync(x => x.ShopId == seed.Shop);
        Assert.Equal(2, sale.ExpiryDecisions!.Count);
        Assert.All(sale.ExpiryDecisions, x => Assert.Equal(sale.Id, x.SaleId));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => db.Database.ExecuteSqlAsync($"UPDATE sales SET expiry_decisions = NULL WHERE id = {sale.Id}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM sales WHERE id = {sale.Id}"));
    }
    [Fact]
    public async Task ReceiptPaths_ValidateRequiredAndDatePairsAndBulkRowsRemainIndependent()
    {
        var seed = await Shop();
        using var client = seed.Client;
        await Policy(client, "Ignore", required: true);
        var barcode = Guid.NewGuid().ToString("N");
        using var missing = await client.PostAsJsonAsync("/api/inventory/inbound", Intake(barcode, "missing", null));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(
            "Expiry.RequiredDateMissing",
            (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        using var invalid = await client.PostAsJsonAsync(
            "/api/inventory/inbound",
            Intake(barcode, "invalid", new(2026, 1, 1), new(2027, 1, 1)));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(await db.Items.Where(x => x.ShopId == seed.Shop).ToListAsync());
            Assert.Empty(await db.PurchaseReceiptValues.Where(x => x.ShopId == seed.Shop).ToListAsync());
            Assert.Empty(await db.SupplierLedgerEntries.Where(x => x.ShopId == seed.Shop).ToListAsync());
        }
        var rows = new[]
        {
            new {
                clientRowId = "good",
                itemName = $"Expiry item {barcode}",
                barcode,
                uom = "pcs",
                batchNumber = "good",
                quantity = 10,
                totalPurchaseCost = 10,
                mrp = 2,
                salesPrice = 2,
                taxRatePercent = 0,
                taxIncluded = false,
                purchaseTaxIncluded = false,
                expiryDate = (DateOnly?)new DateOnly(
                2030,
                1,
                1), manufacturingDate = (DateOnly?)null },
            new {
                clientRowId = "missing",
                itemName = $"Expiry item {barcode}",
                barcode,
                uom = "pcs",
                batchNumber = "missing",
                quantity = 10,
                totalPurchaseCost = 10,
                mrp = 2,
                salesPrice = 2,
                taxRatePercent = 0,
                taxIncluded = false,
                purchaseTaxIncluded = false,
                expiryDate = (DateOnly?)null,
                manufacturingDate = (DateOnly?)null },
            new {
                clientRowId = "invalid",
                itemName = $"Expiry item {barcode}",
                barcode,
                uom = "pcs",
                batchNumber = "invalid",
                quantity = 10,
                totalPurchaseCost = 10,
                mrp = 2,
                salesPrice = 2,
                taxRatePercent = 0,
                taxIncluded = false,
                purchaseTaxIncluded = false,
                expiryDate = (DateOnly?)new DateOnly(
                2026,
                1,
                1), manufacturingDate = (DateOnly?)new DateOnly(2027, 1, 1) },
        };
        using var bulk = await client.PostAsJsonAsync(
            "/api/inventory/inbound/batch",
            new { operationKey = Guid.NewGuid().ToString(), items = rows });
        await VerifyBulkReceiptAsync(seed, bulk);
    }

    private async Task VerifyBulkReceiptAsync(
        (HttpClient Client, Guid Shop, Guid Actor) seed,
        HttpResponseMessage bulk)
    {
        Assert.True(bulk.IsSuccessStatusCode, await bulk.Content.ReadAsStringAsync());
        var result = await bulk.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, result.GetProperty("successCount").GetInt32());
        Assert.Equal(2, result.GetProperty("failedCount").GetInt32());
        using var verify = _factory.Services.CreateScope();
        var saved = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Single(await saved.InventoryBatches.Where(x => x.ShopId == seed.Shop).ToListAsync());
        Assert.Single(await saved.PurchaseReceiptValues.Where(x => x.ShopId == seed.Shop).ToListAsync());
        Assert.Single(await saved.SupplierLedgerEntries.Where(x => x.ShopId == seed.Shop).ToListAsync());
        Assert.Equal(10m, await saved.Inventory.Where(x => x.ShopId == seed.Shop).Select(x => x.Quantity).SingleAsync());
    }
    [Fact]
    public async Task DateOnlyEdit_RequiresCasAndReasonAndRetainsImmutableHistory()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var batch = await Receive(client, barcode, null);
        var diagnostic = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/batches/available?barcode={barcode}");
        var version = diagnostic[0].GetProperty("version").GetUInt32();
        object Edit(
            uint? expected,
            string? reason,
            DateOnly? expiry,
            DateOnly? manufacturing = null) => new
            {
                mrp = 2m,
                salesPrice = 2m,
                taxRatePercent = 0m,
                taxIncluded = false,
                expiryDate = expiry,
                manufacturingDate = manufacturing,
                expectedVersion = expected,
                reason
            };
        var prices = $"/api/inventory/batches/{batch}/prices";
        using var noVersion = await client.PutAsJsonAsync(prices, Edit(null, "date correction", new(2030, 1, 1)));
        Assert.Equal(HttpStatusCode.BadRequest, noVersion.StatusCode);
        using var noReason = await client.PutAsJsonAsync(prices, Edit(version, null, new(2030, 1, 1)));
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        using var badPair = await client.PutAsJsonAsync(prices, Edit(version, "bad label", new(2030, 1, 1), new(2031, 1, 1)));
        Assert.Equal(HttpStatusCode.BadRequest, badPair.StatusCode);
        using var corrected = await client.PutAsJsonAsync(prices, Edit(version, "Read original label", new(2030, 1, 1)));
        Assert.True(corrected.IsSuccessStatusCode, await corrected.Content.ReadAsStringAsync());
        using var stale = await client.PutAsJsonAsync(prices, Edit(version, "stale correction", new(2031, 1, 1)));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var revision = await db.BatchExpiryRevisions.SingleAsync(x => x.ShopId == seed.Shop);
        Assert.Null(revision.PreviousExpiryDate);
        Assert.Equal(new DateOnly(2030, 1, 1), revision.NewExpiryDate);
        Assert.Equal(seed.Actor, revision.ActorUserId);
        Assert.Equal("Read original label", revision.Reason);
        Assert.Equal(version, revision.PreviousBatchVersion);
        Assert.Equal(2, revision.CatalogVersion);
        Assert.Empty(await db.BatchPriceRevisions.Where(x => x.ShopId == seed.Shop).ToListAsync());
        await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => db.Database.ExecuteSqlAsync($"DELETE FROM batch_expiry_revisions WHERE id = {revision.Id}"));
        var updated = await db.InventoryBatches.SingleAsync(x => x.Id == batch);
        using var retail = await client.PutAsJsonAsync(
            $"/api/inventory/batches/{batch}/prices",
            new
            {
                expectedVersion = updated.Version,
                mrp = 2,
                salesPrice = 2,
                taxRatePercent = 0,
                taxIncluded = false,
                expiryDate = new DateOnly(
                2031,
                1,
                1),
                reason = "second label correction"
            });
        Assert.True(retail.IsSuccessStatusCode, await retail.Content.ReadAsStringAsync());
        Assert.Equal(2, await db.BatchExpiryRevisions.CountAsync(x => x.ShopId == seed.Shop));
    }
    [Fact]
    public async Task Fefo_EligibleDatesThenUndatedStableIdentityAndQuarantineConservation()
    {
        var seed = await Shop();
        using var client = seed.Client;
        var barcode = Guid.NewGuid().ToString("N");
        var undated = await Receive(client, barcode, null, "undated");
        var later = await Receive(client, barcode, new(2031, 1, 1), "later");
        var early = await Receive(client, barcode, new(2030, 1, 1), "early");
        var blocked = await Receive(client, barcode, new(2020, 1, 1), "blocked");
        await Policy(client, "Block");
        using (var scope = _factory.Services.CreateScope())
        {
            await QuarantineFixture.SeedAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), early, 9m);
        }

        var goods = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/batches/available?barcode={barcode}");
        Assert.Equal(new[] { early, later, undated }, goods.EnumerateArray().Select(x => x.GetProperty("inventoryBatchId").GetGuid()));
        Assert.Equal(10m, goods[0].GetProperty("quantity").GetDecimal());
        Assert.Equal(1m, goods[0].GetProperty("availableQuantity").GetDecimal());
        var all = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/batches/available?barcode={barcode}&includeUnavailable=true");
        Assert.Equal(4, all.GetArrayLength());
        Assert.Equal(
            0m,
            all.EnumerateArray().Single(
                x => x.GetProperty("inventoryBatchId").GetGuid() == blocked).GetProperty("availableQuantity").GetDecimal());
        using var crafted = await client.PostAsJsonAsync("/api/sales", Sale(early, barcode, duplicate: 2));
        Assert.Equal(HttpStatusCode.BadRequest, crafted.StatusCode);
        using var verify = _factory.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var physical = await db.InventoryBatches.SingleAsync(x => x.Id == early);
        Assert.Equal(10m, physical.Quantity);
        Assert.Equal(9m, physical.QuarantinedQuantity);
    }
}
