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

public sealed partial class SalesReturnAndCreditNoteTests
{
    [Fact]
    public async Task RecordSale_WithCreditNoteAndConcurrentRequests_DoesNotOverRedeemCreditNote()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var seedSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        seedSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureSeedSale(barcode, batchId, seedSaleRequest);

        using var makeSaleResponse = await client.SendAsync(seedSaleRequest);
        makeSaleResponse.EnsureSuccessStatusCode();
        var saleBody = await makeSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureConcurrentCreditNoteReturn(saleItemId, recordReturnRequest);
        var recordReturnResponse = await client.SendAsync(recordReturnRequest);
        var creditNoteCode = await ReadReturnedCreditNoteCodeAsync(recordReturnResponse);
        var creditNoteServiceId = await AddServiceAsync(client, ownerToken, "Credit Test Service", 100m);
        var setupNote = await db.CreditNotes.SingleAsync(c => c.Code == creditNoteCode);
        Assert.Equal(118m, setupNote.AvailableBalance);

        async Task<HttpResponseMessage> sendConcurrentSale()
        {
            var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
            saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            ConfigureCreditRedemption(saleRequest, creditNoteCode, creditNoteServiceId);

            return await client.SendAsync(saleRequest);
        }

        await VerifyConcurrentCreditRedemptionsAsync(creditNoteCode, sendConcurrentSale);
    }

    private static void ConfigureCreditRedemption(HttpRequestMessage saleRequest, string creditNoteCode, Guid creditNoteServiceId)
    {
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Concurrent credit customer",
            customerPhone = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 18m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 100m,
            creditNoteRedemptions = new[]
            {
                new
                {
                    code = creditNoteCode,
                    amount = 100m,
                },
            },
            items = new[]
            {
                new
                {
                    barcode = "SVC-CRDT",
                    batchNumber = string.Empty,
                    itemName = "Credit Test Service",
                    quantity = 1m,
                    costPrice = 0m,
                    salesPrice = 100m,
                    mrp = 0m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = Guid.Empty,
                    lineType = "Service",
                    serviceId = creditNoteServiceId,
                }
            }
        });
    }

    private static async Task<string> ReadReturnedCreditNoteCodeAsync(HttpResponseMessage recordReturnResponse)
    {
        var recordReturnContent = await recordReturnResponse.Content.ReadAsStringAsync();
        Assert.True(recordReturnResponse.StatusCode == HttpStatusCode.OK, recordReturnContent);

        var recordBody = JsonSerializer.Deserialize<JsonElement>(recordReturnContent);
        var returnEntry = recordBody.GetProperty("returns").EnumerateArray().Single();
        var creditNoteCode = returnEntry.GetProperty("creditNote").GetProperty("code").GetString();
        Assert.NotNull(creditNoteCode);
        return creditNoteCode;
    }

    private async Task VerifyConcurrentCreditRedemptionsAsync(
        string creditNoteCode,
        Func<Task<HttpResponseMessage>> sendConcurrentSale)
    {
        var first = Task.Run(sendConcurrentSale);
        var second = Task.Run(sendConcurrentSale);
        var responses = await Task.WhenAll(first, second);

        var responseBodies = await Task.WhenAll(responses.Select(async r =>
            $"{r.StatusCode}:{await r.Content.ReadAsStringAsync()}"));
        var statusSummary = string.Join(", ", responseBodies);
        Console.WriteLine(statusSummary);

        var statusCodes = responses.Select(r => r.StatusCode).ToList();
        Assert.True(statusCodes.Count(codeValue => codeValue == HttpStatusCode.Created) == 1, statusSummary);
        Assert.Contains(HttpStatusCode.Created, statusCodes);
        Assert.True(statusCodes.Count(codeValue => codeValue != HttpStatusCode.Created) == 1, statusSummary);

        var failedResponse = responses.First(r => r.StatusCode != HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Conflict, failedResponse.StatusCode);
        var failedError = await failedResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(default, failedError);
        Assert.True(failedError.TryGetProperty("errors", out var failedErrors) && failedErrors.ValueKind == JsonValueKind.Array);
        var failedErrorCodes = failedErrors.EnumerateArray()
            .Select(error => error.GetProperty("code").GetString())
            .ToList();
        Assert.True(
            failedErrorCodes.Contains("CreditNote.RedeemConflict") || failedErrorCodes.Contains("CreditNote.InsufficientBalance"),
            "Expected redemption failure to be clearly reported.");
        Assert.DoesNotContain("CreditNote.NotFound", failedErrorCodes);

        await using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var dbNote = await verificationDb.CreditNotes.SingleAsync(c => c.Code == creditNoteCode);
        var dbRedemptions = await verificationDb.CreditNoteRedemptions
            .Where(r => r.CreditNoteId == dbNote.Id)
            .ToListAsync();

        Assert.Equal(18m, dbNote.AvailableBalance);
        Assert.Single(dbRedemptions);
    }

    private static void ConfigureSeedSale(string barcode, Guid batchId, HttpRequestMessage seedSaleRequest)
    {
        seedSaleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Seed Customer",
            customerPhone = "+919876543211",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 236m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity = 2m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            }
        });
    }

    private static void ConfigureConcurrentCreditNoteReturn(Guid saleItemId, HttpRequestMessage recordReturnRequest)
    {
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for store credit",
            creditNoteExpiresAt = (DateTimeOffset?)null,
            creditNoteReason = "Concurrent redemption setup",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 118m,
                    notes = (string?)null,
                },
            },
        });
    }

    [Fact]
    public async Task RecordSale_WithCreditNoteAndConcurrentRequestsWithSameIdempotency_DoesNotErrorAndReturnsSameSale()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();
        var idempotencyKey = $"sale-{Guid.NewGuid():N}";

        using var scope = _factory.Services.CreateScope();
        var setupDb = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        using var seedSaleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        var saleId = await CreateReplaySeedSaleAsync(client, ownerToken, barcode, batchId, seedSaleRequest);

        var seededSale = await setupDb.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = seededSale.Items[0].Id;
        using var returnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        var creditNoteServiceId = await AddServiceAsync(client, ownerToken, "Credit Test Service", 100m);
        returnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var creditNoteCode = await IssueCreditNoteAsync(client, saleItemId, returnRequest);
        var customerPhone = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}";

        async Task<HttpResponseMessage> sendConcurrentSale()
        {
            var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
            saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
            saleRequest.Content = JsonContent.Create(new
            {
                idempotencyKey,
                customerId = (Guid?)null,
                customerName = "Concurrent credit customer",
                customerPhone,
                paymentMethod = (int)PaymentMethod.Cash,
                paidAmount = 18m,
                dueAmount = 0m,
                creditNoteAppliedAmount = 100m,
                creditNoteRedemptions = new[]
                {
                    new
                    {
                        code = creditNoteCode,
                        amount = 100m,
                    },
                },
                items = new[]
                {
                    new
                    {
                        barcode = "SVC-CRDT",
                        batchNumber = string.Empty,
                        itemName = "Credit Test Service",
                        quantity = 1m,
                        costPrice = 0m,
                        salesPrice = 100m,
                        mrp = 0m,
                        taxRatePercent = 18m,
                        isPriceIncludingTax = false,
                        inventoryBatchId = Guid.Empty,
                        lineType = "Service",
                        serviceId = creditNoteServiceId,
                    }
                }
            });

            return await client.SendAsync(saleRequest);
        }

        var first = Task.Run(sendConcurrentSale);
        var second = Task.Run(sendConcurrentSale);
        var responses = await Task.WhenAll(first, second);

        await VerifyConcurrentReplayAsync(idempotencyKey, creditNoteCode, responses);
    }

    private static async Task<Guid> CreateReplaySeedSaleAsync(
        HttpClient client,
        string ownerToken,
        string barcode,
        Guid batchId,
        HttpRequestMessage seedSaleRequest)
    {
        seedSaleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        ConfigureReplaySeedSale(barcode, batchId, seedSaleRequest);

        var seedSaleResponse = await client.SendAsync(seedSaleRequest);
        seedSaleResponse.EnsureSuccessStatusCode();
        var seedSaleBody = await seedSaleResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = seedSaleBody.GetProperty("saleId").GetGuid();
        return saleId;
    }

    private static void ConfigureReplaySeedSale(string barcode, Guid batchId, HttpRequestMessage seedSaleRequest)
    {
        seedSaleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"seed-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Seed Customer",
            customerPhone = "+919876543211",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 236m,
            dueAmount = 0m,
            creditNoteAppliedAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-001",
                    itemName = "Test Item",
                    quantity = 2m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = batchId,
                },
            }
        });
    }

    private static async Task<string> IssueCreditNoteAsync(
        HttpClient client,
        Guid saleItemId,
        HttpRequestMessage returnRequest)
    {
        returnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Concurrent same-key credit setup",
            creditNoteExpiresAt = (DateTimeOffset?)null,
            creditNoteReason = "Concurrent same-key setup",
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 118m,
                    notes = (string?)null,
                },
            },
        });
        var returnResponse = await client.SendAsync(returnRequest);
        var returnContent = await returnResponse.Content.ReadAsStringAsync();
        Assert.True(returnResponse.StatusCode == HttpStatusCode.OK, returnContent);

        var returnBody = JsonSerializer.Deserialize<JsonElement>(returnContent);
        var returnEntry = returnBody.GetProperty("returns").EnumerateArray().Single();
        var creditNoteCode = returnEntry.GetProperty("creditNote").GetProperty("code").GetString();
        Assert.NotNull(creditNoteCode);
        return creditNoteCode;
    }

    private async Task VerifyConcurrentReplayAsync(
        string idempotencyKey,
        string creditNoteCode,
        HttpResponseMessage[] responses)
    {
        var statusCodes = responses.Select(response => response.StatusCode).ToList();
        Assert.DoesNotContain(HttpStatusCode.InternalServerError, statusCodes);
        Assert.All(statusCodes, code => Assert.Equal(HttpStatusCode.Created, code));

        var saleIds = await Task.WhenAll(responses.Select(async response =>
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            return body.GetProperty("saleId").GetGuid();
        }));

        Assert.Single(saleIds.Distinct());

        using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var dbNote = await verificationDb.CreditNotes.SingleAsync(c => c.Code == creditNoteCode);
        var dbRedemptions = await verificationDb.CreditNoteRedemptions
            .Where(r => r.CreditNoteId == dbNote.Id)
            .ToListAsync();
        var saleCount = await verificationDb.Sales.CountAsync(s => s.IdempotencyKey == idempotencyKey);

        Assert.Equal(18m, dbNote.AvailableBalance);
        Assert.Single(dbRedemptions);
        Assert.Equal(1, saleCount);
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task RecordSaleReturn_CreditNoteReasonTooLong_ReturnsValidationError()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);

        var barcode = UniqueBarcode();
        var inboundBody = await AddInventoryAsync(client, ownerToken, barcode, "B-001", 10m);
        var batchId = inboundBody.GetProperty("inventoryBatchId").GetGuid();

        using var saleRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        saleRequest.Content = JsonContent.Create(new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId = (Guid?)null,
            customerName = "Credit Note Customer",
            customerPhone = "+919876543210",
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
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
        var saleId = saleBody.GetProperty("saleId").GetGuid();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sale = await db.Sales.Include(s => s.Items).FirstAsync(s => s.Id == saleId);
        var saleItemId = sale.Items[0].Id;

        using var recordReturnRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/sales/{saleId}/returns");
        recordReturnRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        recordReturnRequest.Content = JsonContent.Create(new
        {
            payoutDestination = (int)ReturnPayoutDestination.CreditNote,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = "Return for store credit",
            creditNoteReason = new string('x', 1001),
            items = new[]
            {
                new
                {
                    saleItemId,
                    quantity = 1m,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = 118m,
                    notes = (string?)null,
                },
            },
        });

        var response = await client.SendAsync(recordReturnRequest);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        Assert.Contains(
            problem.GetProperty("errors").EnumerateArray(),
            error => error.GetProperty("code").GetString() == "CreditNoteReason");
    }
#pragma warning restore CA1506
}
