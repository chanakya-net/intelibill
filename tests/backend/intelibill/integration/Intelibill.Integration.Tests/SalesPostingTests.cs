using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class SalesPostingTests(PostgreSqlTestFixture fixture) : SalesControllerTestBase(fixture)
{
    [Fact]
    public async Task RecordSale_CreatesAllRelevantRecords()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);

        var itemId = inboundBody.GetProperty("itemId").GetGuid();
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Walk-in Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 590m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity = 5m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });

        var saleResponse = await client.SendAsync(saleRequest);

        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);

        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();
        var invoiceNumber = saleBody.GetProperty("invoiceNumber").GetString()!;

        Assert.Matches("^A/[0-9]{4}/[0-9]{6}$", invoiceNumber);
        Assert.True(invoiceNumber.Length <= 16);
        Assert.Equal(590m, saleBody.GetProperty("totalAmount").GetDecimal());
        var document = saleBody.GetProperty("document");
        Assert.Equal("TaxInvoice", document.GetProperty("documentType").GetString());
        Assert.Equal(invoiceNumber, document.GetProperty("number").GetString());
        Assert.False(saleBody.GetProperty("isLegacyDocument").GetBoolean());
        Assert.Equal(
            ["Cgst:45", "Sgst:45"],
            document.GetProperty("totals").GetProperty("components").EnumerateArray()
                .Select(c => $"{c.GetProperty("kind").GetString()}:{c.GetProperty("amount").GetDecimal():0.##}"));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var sale = await db.Sales.Include(s => s.Items).FirstOrDefaultAsync(s => s.Id == saleId);
        Assert.NotNull(sale);
        Assert.Single(sale!.Items);
        Assert.Equal(590m, sale.TotalAmount);

        var tx = await db.StockTransactions
            .FirstOrDefaultAsync(t => t.InventoryBatchId == batchId && t.TransactionType == StockTransactionType.Out);
        Assert.NotNull(tx);
        Assert.Equal(-5m, tx!.Quantity);
        Assert.Equal(invoiceNumber, tx.ReferenceNumber);

        var batch = await db.InventoryBatches.FirstOrDefaultAsync(b => b.Id == batchId);
        Assert.NotNull(batch);
        Assert.Equal(45m, batch!.Quantity);

        var inventory = await db.Inventory.FirstOrDefaultAsync(i => i.ItemId == itemId);
        Assert.NotNull(inventory);
        Assert.Equal(45m, inventory!.Quantity);
    }

    [Fact]
    public async Task RecordSale_ServiceOnly_DoesNotMutateStock()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var serviceId = await AddServiceAsync(client, ownerToken, "Wheel Alignment", 500m);

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Walk-in Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 590m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode = "SVC-001",
                    batchNumber = string.Empty,
                    itemName = "Wheel Alignment",
                    quantity = 1m,
                    costPrice = 0m,
                    salesPrice = 500m,
                    mrp = 0m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = Guid.Empty,
                    lineType = "Service",
                    serviceId,
                },
            },
        });

        var saleResponse = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);

        Assert.Single(sale.Items);
        Assert.Equal(SaleLineType.Service, sale.Items[0].LineType);
        Assert.Equal(serviceId, sale.Items[0].ServiceId);
        Assert.Equal(0, await db.StockTransactions.CountAsync());
    }

    [Fact]
    public async Task RecordSale_Mixed_OnlyMutatesGoodsStock()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();
        var itemId = inboundBody.GetProperty("itemId").GetGuid();
        var serviceId = await AddServiceAsync(client, ownerToken, "Bike Wash", 500m);

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Walk-in Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 708m,
            dueAmount = 0m,
            items = new object[]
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
                    lineType = "Goods",
                },
                new
                {
                    barcode = "SVC-002",
                    batchNumber = string.Empty,
                    itemName = "Bike Wash",
                    quantity = 1m,
                    costPrice = 0m,
                    salesPrice = 500m,
                    mrp = 0m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = Guid.Empty,
                    lineType = "Service",
                    serviceId,
                },
            },
        });

        var saleResponse = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var saleId = (await saleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
        var sale = await db.Sales.Include(s => s.Items).SingleAsync(s => s.Id == saleId);
        var batch = await db.InventoryBatches.SingleAsync(x => x.Id == batchId);
        var inventory = await db.Inventory.SingleAsync(x => x.ItemId == itemId);
        var stockTransactions = await db.StockTransactions
            .Where(x => x.InventoryBatchId == batchId && x.TransactionType == StockTransactionType.Out)
            .ToListAsync();

        Assert.Equal(2, sale.Items.Count);
        Assert.Contains(sale.Items, x => x.LineType == SaleLineType.Goods);
        Assert.Contains(sale.Items, x => x.LineType == SaleLineType.Service && x.ServiceId == serviceId);
        Assert.Single(stockTransactions);
        Assert.Equal(9m, batch.Quantity);
        Assert.Equal(9m, inventory.Quantity);
    }

    [Fact]
    public async Task RecordSale_NumbersConsecutivelyAndAReplayKeepsItsNumber()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();
        var firstKey = $"sale-{Guid.NewGuid():N}";

        using var first = await PostSaleAsync(client, ownerToken, SimpleSale(barcode, batchId, firstKey));
        using var second = await PostSaleAsync(client, ownerToken, SimpleSale(barcode, batchId));
        using var replay = await PostSaleAsync(client, ownerToken, SimpleSale(barcode, batchId, firstKey));

        var firstNumber = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("invoiceNumber").GetString()!;
        var secondNumber = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("invoiceNumber").GetString()!;
        var replayNumber = (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("invoiceNumber").GetString()!;
        Assert.EndsWith("/000001", firstNumber);
        Assert.EndsWith("/000002", secondNumber);
        Assert.Equal(firstNumber, replayNumber);
    }

    [Fact]
    public async Task RecordSale_InterstatePlaceOfSupply_ChargesIgst()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();

        using var response = await PostSaleAsync(client, ownerToken, SimpleSale(barcode, batchId, placeOfSupplyStateCode: "33"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var document = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("document");
        Assert.True(document.GetProperty("isInterstate").GetBoolean());
        Assert.Equal("33", document.GetProperty("placeOfSupplyStateCode").GetString());
        var component = Assert.Single(document.GetProperty("totals").GetProperty("components").EnumerateArray().ToList());
        Assert.Equal("Igst", component.GetProperty("kind").GetString());
        Assert.Equal(18m, component.GetProperty("amount").GetDecimal());
        Assert.Equal(118m, document.GetProperty("totals").GetProperty("invoiceTotal").GetDecimal());
    }

    [Fact]
    public async Task RecordSale_WhenTaxProfileNotDeclared_IsRefusedWithoutPosting()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client), declareTaxProfile: false);
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();

        using var response = await PostSaleAsync(client, ownerToken, SimpleSale(barcode, batchId));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = Assert.Single(
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray().ToList());
        Assert.Equal("Invoice.TaxProfileRequired", error.GetProperty("code").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(b => b.Id == batchId)).Quantity);
        Assert.False(await db.Sales.AnyAsync(s => s.Items.Any(i => i.InventoryBatchId == batchId)));
    }

    [Fact]
    public async Task RecordSale_DocumentSurvivesShopAndCustomerEdits()
    {
        using var client = CreateClient();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client));
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var barcode = UniqueBarcode();
        var batchId = (await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();
        var customerId = await AddCustomerAsync(
            client,
            ownerToken,
            "Original Buyer",
            $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
            true);

        using var posted = await PostSaleAsync(client, ownerToken, SimpleSale(barcode, batchId, customerId: customerId));
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var saleId = (await posted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();
        var before = await GetDocumentTextAsync(client, ownerToken, saleId);

        using (var rename = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}"))
        {
            rename.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            rename.Content = JsonContent.Create(
                new
                {
                    name = "Renamed Shop",
                    address = "1 New Road",
                    city = "Mysuru",
                    state = "Karnataka",
                    pincode = "570001",
                    gstNumber = (string?)null
                });
            (await client.SendAsync(rename)).EnsureSuccessStatusCode();
        }

        using (var redeclare = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}/tax-profile"))
        {
            redeclare.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            redeclare.Content = JsonContent.Create(
                new
                {
                    legalName = "New Legal Name",
                    stateCode = "29",
                    taxRegime = "Unregistered",
                    gstNumber = (string?)null,
                    invoiceSeriesCode = "B"
                });
            (await client.SendAsync(redeclare)).EnsureSuccessStatusCode();
        }

        using (var editCustomer = new HttpRequestMessage(HttpMethod.Put, $"/api/customers/{customerId}"))
        {
            editCustomer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            editCustomer.Content = JsonContent.Create(
                new
                {
                    name = "Renamed Buyer",
                    phoneNumber = "+919999999999",
                    address = "Elsewhere",
                    isActive = true,
                    creditLimit = 1_000_000m,
                    creditPolicyMode = "Enforced"
                });
            (await client.SendAsync(editCustomer)).EnsureSuccessStatusCode();
        }

        var after = await GetDocumentTextAsync(client, ownerToken, saleId);
        Assert.Equal(before, after);
        Assert.Contains("Original Buyer", after, StringComparison.Ordinal);
        Assert.DoesNotContain("Renamed", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecordSale_SecondShopUnderOneGstin_CannotNumberInTheSameSeries()
    {
        using var client = CreateClient();
        var gstin = TestTaxProfile.NewGstin();
        var firstToken = await CreateShopAsync(client, await RegisterAsync(client), gstin: gstin);
        var secondToken = await CreateShopAsync(client, await RegisterAsync(client), gstin: gstin);
        var thirdToken = await CreateShopAsync(client, await RegisterAsync(client), gstin: gstin, seriesCode: "B");

        async Task<HttpResponseMessage> SellAsync(string token)
        {
            var barcode = UniqueBarcode();
            var batchId = (await AddInventoryAsync(client, token, barcode, "B-001", 10m)).GetProperty("inventoryBatchId").GetGuid();
            return await PostSaleAsync(client, token, SimpleSale(barcode, batchId));
        }

        using var first = await SellAsync(firstToken);
        using var second = await SellAsync(secondToken);
        using var third = await SellAsync(thirdToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var error = Assert.Single((await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray().ToList());
        Assert.Equal("Invoice.SeriesRegisteredToAnotherShop", error.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Created, third.StatusCode);
        Assert.StartsWith(
            "B/",
            (await third.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("invoiceNumber").GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateShop_DifferentGstinAfterDeclaration_IsRefused()
    {
        using var client = CreateClient();
        var gstin = TestTaxProfile.NewGstin();
        var ownerToken = await CreateShopAsync(client, await RegisterAsync(client), gstin: gstin);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{shopId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        request.Content = JsonContent.Create(
            new
            {
                name = "Renamed",
                address = "1 Road",
                city = "Mysuru",
                state = "Karnataka",
                pincode = "570001",
                gstNumber = TestTaxProfile.NewGstin()
            });
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single(
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").EnumerateArray().ToList());
        Assert.Equal("Shop.GstinManagedByTaxProfile", error.GetProperty("code").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(gstin, (await db.Shops.SingleAsync(s => s.Id == shopId)).GstNumber);
    }

    [Fact]
    public async Task RecordSale_WithPriceMismatch_ReturnsCreatedWithWarning()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = (string?)null,
            customerPhone = (string?)null,
            paymentMethod = (int)PaymentMethod.UPI,
            paidAmount = 236m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity = 2m,
                    costPrice = 80m,
                    salesPrice = 105m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });

        var saleResponse = await client.SendAsync(saleRequest);

        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var warnings = saleBody.GetProperty("warnings").EnumerateArray().ToList();
        Assert.NotEmpty(warnings);
    }

    [Fact]
    public async Task RecordSale_WithDue_CreatesCustomerLedgerEntry()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 50m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        Guid customerId;
        using (var addCustomerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/customers"))
        {
            addCustomerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            addCustomerRequest.Content = JsonContent.Create(new
            {
                name = "Due Customer",
                phoneNumber = "+919876543210",
                address = "12 Market Road",
                isActive = true,
                creditLimit = 1_000_000m,
                creditPolicyMode = "Enforced",
            });

            var addCustomerResponse = await client.SendAsync(addCustomerRequest);
            Assert.Equal(HttpStatusCode.Created, addCustomerResponse.StatusCode);
            var addCustomerBody = await addCustomerResponse.Content.ReadFromJsonAsync<JsonElement>();
            customerId = addCustomerBody.GetProperty("customerId").GetGuid();
        }

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = "Due Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Credit,
            paidAmount = 0m,
            dueAmount = 118m,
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
                },
            },
        });
        var saleResponse = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var saleBody = await saleResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(118m, saleBody.GetProperty("dueAmount").GetDecimal());
        Assert.Equal("Due Customer", saleBody.GetProperty("customerName").GetString());
        Assert.Equal("+919876543210", saleBody.GetProperty("customerPhone").GetString());

        using var detailRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/sales/{saleBody.GetProperty("saleId").GetGuid()}");
        detailRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var detailResponse = await client.SendAsync(detailRequest);

        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detail = await detailResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Due Customer", detail.GetProperty("customerName").GetString());
        Assert.Equal("+919876543210", detail.GetProperty("customerPhone").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstOrDefaultAsync(s => s.Id == saleBody.GetProperty("saleId").GetGuid());
        Assert.NotNull(sale);
        Assert.Equal(PaymentMethod.Credit, sale!.PaymentMethod);
    }

    [Fact]
    public async Task RecordSale_StaffCanRecordSale()
    {
        using var client = CreateClient();
        var ownerToken = await RegisterAsync(client);
        var ownerScopedToken = await CreateShopAsync(client, ownerToken);

        var staffEmail = UniqueEmail();
        var staffPassword = "Pass123!Aa";
        using var addUserRequest = new HttpRequestMessage(HttpMethod.Post, "/api/users");
        addUserRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerScopedToken);
        addUserRequest.Content = JsonContent.Create(new
        {
            shopIds = new[] { await GetShopIdFromTokenAsync(client, ownerScopedToken) },
            email = staffEmail,
            firstName = "Staff",
            lastName = "Sales",
            phoneNumber = "+919876543211",
            password = staffPassword,
            confirmPassword = staffPassword,
            role = "Staff",
        });
        var addUserResponse = await client.SeedVerifiedStaffAsync(addUserRequest);
        addUserResponse.EnsureSuccessStatusCode();

        var staffToken = await LoginAsync(client, staffEmail, staffPassword);
        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerScopedToken, barcode, "B-STAFF", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staffToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Staff Sale",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-STAFF",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });
        var saleResponse = await client.SendAsync(saleRequest);

        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
    }

    [Fact]
    public async Task RecordSale_WhenPaidDueDoNotMatchDiscountedTotal_ReturnsBadRequest()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-MISMATCH", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Mismatch",
            customerPhone = "+919876543200",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 999m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-MISMATCH",
                    itemName = "Test Item",
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            },
        });

        var response = await client.SendAsync(saleRequest);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
