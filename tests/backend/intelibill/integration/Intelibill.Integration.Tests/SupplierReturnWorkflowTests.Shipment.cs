using Intelibill.Tests.Fixtures;
using Intelibill.Domain.Entities;
using Npgsql;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Linq;
using Intelibill.Domain.Enums;
using Intelibill.Api.Controllers;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
namespace Intelibill.Integration.Tests;

public sealed partial class SupplierReturnWorkflowTests
{
    [Fact]
    public async Task PaidReceiptReturn_PreservesAllocationsAndShowsSupplierCredit()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/suppliers/{x.Supplier}/payments",
                new
                {
                    amount = 1000,
                    paymentDate = DateOnly.FromDateTime(
                    DateTime.UtcNow),
                    operationKey = Guid.NewGuid().ToString(),
                    method = "Cash",
                    allocations = new[] { new {
                        targetId = x.Receipt,
                        amount = 1000 } }
                }));
        var before = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        await JsonAsync(
            await client.PostAsJsonAsync(
                "/api/supplier-returns",
                Shipment(before, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), accepted: true)));
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(1000, after.GetProperty("allocatedPaymentAmount").GetDecimal());
        Assert.Equal(700, after.GetProperty("netPayableAmount").GetDecimal());
        Assert.Equal(0, after.GetProperty("outstandingAmount").GetDecimal());
        Assert.Equal(300, after.GetProperty("supplierCreditAmount").GetDecimal());
        var balances = await JsonAsync(await client.GetAsync($"/api/payments/balances?partyType=Supplier&partyId={x.Supplier}"));
        var row = Assert.Single(balances.GetProperty("purchaseReceipts").EnumerateArray());
        Assert.Equal(300, row.GetProperty("supplierCreditAmount").GetDecimal());
        Assert.Equal(300, row.GetProperty("returnCreditAmount").GetDecimal());
    }
    [Theory]
    [InlineData(11, 300)]
    [InlineData(0, 300)]
    [InlineData(0.1, 300)]
    [InlineData(3, -1)]
    [InlineData(3, 0.001)]
    public async Task InvalidShipment_RollsBackAllFacts(decimal quantity, decimal credit)
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var response = await client.PostAsJsonAsync(
            "/api/supplier-returns",
            Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), quantity, credit));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(10, after.GetProperty("availableQuantity").GetDecimal());
        Assert.Empty(after.GetProperty("returns").EnumerateArray());
    }
    [Fact]
    public async Task ChangedPayload_KeyConflict_AndShipmentBlocksOldVoidAndCostCorrection()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var key = Guid.NewGuid().ToString();
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, key)));
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, key, 2))).StatusCode);
        Assert.False((await client.PostAsJsonAsync($"/api/inventory/batches/{x.Batch}/void", new { })).IsSuccessStatusCode);
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var correction = await client.PostAsJsonAsync(
            $"/api/inventory/receipts/{x.Receipt}/cost-corrections",
            new { expectedVersion = after.GetProperty("receiptVersion").GetUInt32(), revisedTotalCost = 900, reason = "Correct cost" });
        Assert.Equal(HttpStatusCode.Conflict, correction.StatusCode);
    }
    [Fact]
    public async Task CrossShopHistory_IsHidden()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var other = await SetupAsync();
        using var foreign = other.Client;
        Assert.Equal(HttpStatusCode.NotFound, (await foreign.GetAsync($"/api/purchase-receipts/{x.Receipt}")).StatusCode);
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var returned = await JsonAsync(
            await client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString())));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await foreign.GetAsync($"/api/supplier-returns/{returned.GetProperty("returnId").GetGuid()}")).StatusCode);
    }
    [Fact]
    public async Task ConcurrentShipments_NoLostStock()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var responses = await Task.WhenAll(
            client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 7)),
            client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 7)));
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(3, after.GetProperty("availableQuantity").GetDecimal());
        Assert.Single(after.GetProperty("returns").EnumerateArray());
    }

    [Fact]
    public async Task CountHistory_OldVoidAndFullReversalCannotBypass()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var count = await client.PostAsJsonAsync(
            $"/api/inventory/batches/{x.Batch}/count",
            new { expectedVersion = detail.GetProperty("batchVersion").GetUInt32(), countedQuantity = 10, reason = "Confirmed stock" });
        await JsonAsync(count);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/inventory/batches/{x.Batch}/void", new { })).StatusCode);
    }

    [Fact]
    public async Task ManagerPendingOnly_AndRoleRevokedBeforeReplayDenied()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        string? email;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var receipt = await db.PurchaseReceiptValues.SingleAsync(r => r.Id == x.Receipt);
            var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == receipt.ShopId);
            membership.SetRole(ShopRole.Manager);
            email = (await db.Users.SingleAsync(u => u.Id == membership.UserId)).Email;
            await db.SaveChangesAsync();
        }
        var login = await JsonAsync(await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "Pass123!Aa" }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("accessToken").GetString());
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var key = Guid.NewGuid().ToString();
        var pending = Shipment(detail, x.Supplier, x.Receipt, key);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync(
                "/api/supplier-returns",
                Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), accepted: true))).StatusCode);
        var result = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", pending));
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync(
                $"/api/supplier-returns/{result.GetProperty("returnId").GetGuid()}/credit",
                new
                {
                    operationKey = Guid.NewGuid().ToString(),
                    expectedVersion = result.GetProperty(
                    "version").GetUInt32(),
                    reason = "Agreed credit",
                    lines = new[] { new { returnLineId = result.GetProperty(
                        "lines")[0].GetProperty("returnLineId").GetGuid(), acceptedAmount = 300 } }
                })).StatusCode);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var receipt = await db.PurchaseReceiptValues.SingleAsync(r => r.Id == x.Receipt);
            var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == receipt.ShopId);
            membership.SetRole(ShopRole.Staff);
            await db.SaveChangesAsync();
        }
        Assert.Contains(
            (await client.PostAsJsonAsync("/api/supplier-returns", pending)).StatusCode,
            new[] { HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized });
    }
    [Fact]
    public async Task ZeroCredit_HasEvidenceWithoutLedger_AndCannotAcceptTwice()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var result = await JsonAsync(
            await client.PostAsJsonAsync(
                "/api/supplier-returns",
                Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), credit: 0, accepted: true)));
        Assert.Equal("CreditAccepted", result.GetProperty("status").GetString());
        Assert.Equal(0, result.GetProperty("lines")[0].GetProperty("acceptedAmount").GetDecimal());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("lines")[0].GetProperty("supplierLedgerEntryId").ValueKind);
        var response = await client.PostAsJsonAsync(
            $"/api/supplier-returns/{result.GetProperty("returnId").GetGuid()}/credit",
            new
            {
                operationKey = Guid.NewGuid().ToString(),
                expectedVersion = result.GetProperty(
                "version").GetUInt32(),
                reason = "Second agreement",
                lines = new[] { new { returnLineId = result.GetProperty(
                    "lines")[0].GetProperty("returnLineId").GetGuid(), acceptedAmount = 0 } }
            });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
    [Fact]
    public async Task CountAddedQuantity_DoesNotRaiseReceiptCeiling()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/inventory/batches/{x.Batch}/count",
                new
                {
                    expectedVersion = detail.GetProperty(
                    "batchVersion").GetUInt32(),
                    countedQuantity = 20,
                    reason = "Found more stock"
                }));
        detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Equal(10, detail.GetProperty("returnableQuantity").GetDecimal());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/supplier-returns",
                Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString(), 11))).StatusCode);
    }
    [Fact]
    public async Task FullReversal_UsesCorrectedExactTotal_AndReplaysOnce()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/inventory/receipts/{x.Receipt}/cost-corrections",
                new
                {
                    expectedVersion = detail.GetProperty(
                    "receiptVersion").GetUInt32(),
                    revisedTotalCost = 1100,
                    reason = "Invoice correction"
                }));
        detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var payload = new
        {
            operationKey = Guid.NewGuid().ToString(),
            reason = "Wrong receipt",
            expectedReceiptVersion = detail.GetProperty(
            "receiptVersion").GetUInt32(),
            expectedBatchVersion = detail.GetProperty("batchVersion").GetUInt32()
        };
        var result = await JsonAsync(await client.PostAsJsonAsync($"/api/purchase-receipts/{x.Receipt}/reversal", payload));
        Assert.Equal(1100, result.GetProperty("lots")[0].GetProperty("effectiveAmount").GetDecimal());
        var replay = await JsonAsync(await client.PostAsJsonAsync($"/api/purchase-receipts/{x.Receipt}/reversal", payload));
        Assert.Equal(result.GetRawText(), replay.GetRawText());
        var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        Assert.Single(after.GetProperty("reversals").EnumerateArray());
        Assert.Equal(1100, after.GetProperty("effectiveTotalCost").GetDecimal());
    }
    [Fact]
    public async Task Snapshot_SurvivesSupplierAndItemRename()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var document = await JsonAsync(
            await client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString())));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var supplier = await db.Suppliers.SingleAsync(s => s.Id == x.Supplier);
            supplier.Update("Renamed supplier", null, null, new(null, null, null), TestSupplierProfiles.Karnataka, true, false);
            var batch = await db.InventoryBatches.Include(b => b.Item).SingleAsync(b => b.Id == x.Batch);
            batch.ReviseRetailTerms(
                "Renamed live batch",
                batch.Mrp,
                batch.SalesPrice,
                batch.TaxRatePercent,
                batch.TaxIncluded,
                batch.ExpiryDate,
                batch.ManufacturingDate,
                batch.CreatedBy);
            batch.Item.Update("Renamed live item", batch.Item.Description, batch.Item.Barcode, true, batch.CreatedBy);
            await db.SaveChangesAsync();
        }
        var reloaded = await JsonAsync(await client.GetAsync($"/api/supplier-returns/{document.GetProperty("returnId").GetGuid()}"));
        Assert.Equal("Return supplier", reloaded.GetProperty("supplierName").GetString());
        Assert.Equal("Return item", reloaded.GetProperty("lines")[0].GetProperty("itemName").GetString());
        Assert.Equal("NOS", reloaded.GetProperty("lines")[0].GetProperty("uqc").GetString());
        Assert.Equal(
            detail.GetProperty("batchNumber").GetString(),
            reloaded.GetProperty("lines")[0].GetProperty("batchNumberSnapshot").GetString());
        var history = await JsonAsync(await client.GetAsync($"/api/supplier-returns?supplierId={x.Supplier}&status=PendingSupplierCredit"));
        Assert.Single(history.EnumerateArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task GroupReversal_ExactLotsAtomic_AndPoReceivedRemainsHistorical(bool shipFirst, bool quarantineHistory)
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var (barcode, poId, poLineId) = await CreateOrderForReversalAsync(x, client);
        object Lot(
            int quantity) => new
            {
                clientLineId = Guid.NewGuid(),
                purchaseOrderLineId = poLineId,
                barcode,
                batchNumber = $"PO-{Guid.NewGuid():N}",
                quantity,
                totalPurchaseCost = quantity * 100,
                mrp = 150,
                salesPrice = 120,
                taxRatePercent = 0,
                taxIncluded = false,
                purchaseTaxIncluded = false,
                expiryDate = quarantineHistory ? (DateOnly?)BusinessDates.Today.AddDays(
                -1) : null
            };
        await JsonAsync(
            await client.PostAsJsonAsync(
                $"/api/purchase-orders/{poId}/receipts",
                new { operationId = Guid.NewGuid(), lines = new[] { Lot(4), Lot(6) } }));
        var po = await JsonAsync(await client.GetAsync($"/api/purchase-orders/{poId}"));
        var group = po.GetProperty("receipts")[0];
        var groupId = group.GetProperty("receiptId").GetGuid();
        var sourceIds = group.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("receiptValueId").GetGuid()).ToArray();
        Assert.Equal(2, sourceIds.Length);
        if (shipFirst)
        {
            var first = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{sourceIds[0]}"));
            var document = await JsonAsync(
                await client.PostAsJsonAsync(
                    "/api/supplier-returns",
                    Shipment(first, x.Supplier, sourceIds[0], Guid.NewGuid().ToString(), 1, 100)));
            Assert.NotEqual(JsonValueKind.Null, document.GetProperty("lines")[0].GetProperty("purchaseOrderReceiptLineId").ValueKind);
        }
        if (quarantineHistory)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var batchId = await db.PurchaseReceiptValues.Where(r => r.Id == sourceIds[0]).Select(r => r.InventoryBatchId).SingleAsync();
            await QuarantineFixture.SeedAsync(db, batchId, 1m);
        }
        var details = await Task.WhenAll(
            sourceIds.Select(async id => await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{id}"))));
        var result = await ReverseDeliveryAsync(client, groupId, details);
        if (shipFirst || quarantineHistory)
        {
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
            foreach (var id in sourceIds)
            {
                var after = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{id}"));
                Assert.False(after.GetProperty("isVoided").GetBoolean());
                Assert.Empty(after.GetProperty("reversals").EnumerateArray());
            }
        }
        else
        {
            var reversed = await JsonAsync(result);
            Assert.Equal(2, reversed.GetProperty("lots").GetArrayLength());
            var after = await JsonAsync(await client.GetAsync($"/api/purchase-orders/{poId}"));
            Assert.Equal(10, after.GetProperty("receivedQuantity").GetInt32());
            Assert.Equal(0, after.GetProperty("netRetainedQuantity").GetDecimal());
            Assert.Equal("Received", after.GetProperty("status").GetString());
        }
    }

    private static async Task<HttpResponseMessage> ReverseDeliveryAsync(HttpClient client, Guid groupId, JsonElement[] details)
    {
        var payload = new
        {
            operationKey = Guid.NewGuid().ToString(),
            reason = "Entire delivery entered incorrectly",
            lines = details.Select(
            d => new
            {
                receiptValueId = d.GetProperty(
                "receiptValueId").GetGuid(),
                expectedReceiptVersion = d.GetProperty(
                    "receiptVersion").GetUInt32(),
                expectedBatchVersion = d.GetProperty("batchVersion").GetUInt32()
            }).ToArray()
        };
        var result = await client.PostAsJsonAsync($"/api/purchase-order-receipts/{groupId}/reversal", payload);
        return result;
    }

    private async Task<(string barcode, Guid poId, Guid poLineId)> CreateOrderForReversalAsync(
        (HttpClient Client, Guid Supplier, Guid Receipt, Guid Batch) x,
        HttpClient client)
    {
        Guid itemId;
        string barcode;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var source = await db.PurchaseReceiptValues.SingleAsync(r => r.Id == x.Receipt);
            var item = await db.Items.SingleAsync(it => it.Id == source.ItemId);
            itemId = item.Id;
            barcode = item.Barcode;
        }
        var draft = await JsonAsync(
            await client.PostAsJsonAsync(
                "/api/purchase-orders",
                new
                {
                    supplierId = x.Supplier,
                    lines = new[] { new {
                    itemId,
                    description = "PO goods",
                    expectedQuantity = 10,
                    unitCost = 100 } }
                }));
        var poId = draft.GetProperty("purchaseOrderId").GetGuid();
        var poLineId = draft.GetProperty("lines")[0].GetProperty("lineId").GetGuid();
        await JsonAsync(await client.PostAsJsonAsync($"/api/purchase-orders/{poId}/place", new { }));
        return (barcode, poId, poLineId);
    }

    [Fact]
    public async Task RestrictedRole_ForgedCrossTenantChildIsRejected()
    {
        var x = await SetupAsync();
        using var client = x.Client;
        var y = await SetupAsync();
        using var other = y.Client;
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{x.Receipt}"));
        var document = await JsonAsync(
            await client.PostAsJsonAsync("/api/supplier-returns", Shipment(detail, x.Supplier, x.Receipt, Guid.NewGuid().ToString())));
        var line = document.GetProperty("lines")[0];
        Guid foreignShop;
        Guid ownItem;
        Guid ownMovement;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var ownReceipt = await db.PurchaseReceiptValues.SingleAsync(r => r.Id == y.Receipt);
            foreignShop = ownReceipt.ShopId;
            ownItem = ownReceipt.ItemId;
            ownMovement = (await db.StockTransactions.SingleAsync(m => m.InventoryBatchId == y.Batch)).Id;
        }
        await using var connection = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await connection.OpenAsync();
        await using (var setting = new NpgsqlCommand("select set_config('app.active_shop_id',@shop,false)", connection))
        { setting.Parameters.AddWithValue("shop", foreignShop.ToString()); await setting.ExecuteNonQueryAsync(); }
        await using (var hidden = new NpgsqlCommand("select count(*) from supplier_returns where id=@id", connection))
        {
            hidden.Parameters.AddWithValue("id", document.GetProperty("returnId").GetGuid());
            Assert.Equal(0L, await hidden.ExecuteScalarAsync());
        }
        await using var forged = new NpgsqlCommand("""
            insert into supplier_return_lines(id,created_at,shop_id,supplier_return_id,receipt_value_id,
                inventory_batch_id,item_id,quantity,proposed_credit_amount,received_quantity,effective_total_cost,
                item_name,uqc,stock_transaction_id)
            values(@id,now(),@shop,@parent,@receipt,@batch,@item,1,0,10,1000,'Forged','NOS',@movement)
            """, connection);
        forged.Parameters.AddWithValue("id", Guid.NewGuid());
        forged.Parameters.AddWithValue("shop", foreignShop);
        forged.Parameters.AddWithValue("parent", document.GetProperty("returnId").GetGuid());
        forged.Parameters.AddWithValue("receipt", y.Receipt);
        forged.Parameters.AddWithValue("batch", y.Batch);
        forged.Parameters.AddWithValue("item", ownItem);
        forged.Parameters.AddWithValue("movement", ownMovement);
        var exception = await Assert.ThrowsAsync<PostgresException>(async () => await forged.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }
}
