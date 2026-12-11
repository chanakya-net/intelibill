using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Data;
using Intelibill.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class SupplierBillRecordingTests : IAsyncLifetime
{
    private readonly ApiWebApplicationFactory _factory;
    private readonly BillReadCommands _billReads = new();

    public SupplierBillRecordingTests(PostgreSqlTestFixture fixture)
    {
        _factory = new(fixture, services => services.AddSingleton<IInterceptor>(_billReads));
    }

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Preview_ComputesThePrintedTotalWithoutBooking()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var body = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills/preview",
            Bill(supplier, "INV-001", Guid.NewGuid(), total: 115m)));
        Assert.Equal(118m, body.GetProperty("documentTotal").GetDecimal());
        Assert.False(body.GetProperty("totalMatchesEntered").GetBoolean());
        Assert.Equal(9m, body.GetProperty("cgstTotal").GetDecimal());
        var list = await JsonAsync(await client.GetAsync("/api/supplier-bills"));
        Assert.Empty(list.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task RecordAndReplay_FromPurchaseOrder_CommitOnePostingAndLinkTheLot()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var lot = await ReceivePurchaseOrderLotAsync(client, supplier);
        var key = Guid.NewGuid();
        var request = Bill(supplier, "INV-001", key, lot: lot);
        var recorded = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", request));
        var bill = recorded.GetProperty("id").GetGuid();
        var replay = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", request));
        Assert.Equal(bill, replay.GetProperty("id").GetGuid());
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{lot}"));
        Assert.Equal(bill, detail.GetProperty("supplierBillId").GetGuid());
        var lots = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplier}"));
        Assert.DoesNotContain(lots.EnumerateArray(), item => item.GetProperty("receiptValueId").GetGuid() == lot);

        using var services = _factory.Services.CreateScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var count = await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*)::int AS \"Value\" FROM gst_inward_lines WHERE supplier_bill_id = {bill} AND taxable_value = 100 AND cgst = 9")
            .SingleAsync();
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Record_SameNormalizedDocumentDuringTheYear_ReturnsConflict()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "INV-001", Guid.NewGuid())));
        using var duplicate = await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "inv/1", Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("SupplierBill.DuplicateDocument", await duplicate.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Record_DistinctNumbersThatShareTheMatchingKey_AreBothRecorded()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "1/15", Guid.NewGuid())));
        var second = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "11/5", Guid.NewGuid())));
        Assert.NotEqual(Guid.Empty, second.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Record_ARecordedExpenseWithSameGstDocumentKey_ReturnsConflict()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await JsonAsync(await client.PostAsJsonAsync("/api/expenses", new
        {
            categoryName = "Maintenance",
            amount = 118,
            paidTo = "Invoice supplier",
            expenseDate = BusinessDates.Today,
            treatment = "Operating",
            operationKey = Guid.NewGuid().ToString(),
            gst = new
            {
                supplierId = supplier,
                billNumber = "INV-0003",
                billDate = BusinessDates.Today,
                hsnSac = "998313",
                supplyClass = "Taxable",
                taxableValue = 100,
                ratePercent = 18,
                itcEligibility = "Eligible",
            },
        }));

        using var duplicate = await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "inv/3", Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("SupplierBill.DuplicateDocument", await duplicate.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task List_FetchesTheNextSameDateBillWithoutDuplicatingThePreviousPage()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var first = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "INV-1", Guid.NewGuid())));
        var second = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "INV-2", Guid.NewGuid())));
        _billReads.Commands.Clear();
        var path = $"/api/supplier-bills?supplierId={supplier}&status=Recorded&pageSize=1";
        var page = await JsonAsync(await client.GetAsync(path));
        var id = page.GetProperty("items")[0].GetProperty("id").GetGuid();
        var cursor = page.GetProperty("nextCursor").GetString();
        var next = await JsonAsync(await client.GetAsync($"{path}&cursor={cursor}"));
        var nextId = next.GetProperty("items")[0].GetProperty("id").GetGuid();

        Assert.NotEqual(id, nextId);
        Assert.Null(next.GetProperty("nextCursor").GetString());
        Assert.True(new HashSet<Guid> { id, nextId }.SetEquals([first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid()]));
        var queries = _billReads.Commands.ToArray();
        Assert.Equal(2, queries.Length);
        Assert.All(queries, query =>
        {
            Assert.Contains("LIMIT", query.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("OFFSET", query.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("supplier_bill_lines", query.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(2, query.NumericParameters);
        });
        Assert.Contains("booking_date <", queries[1].Sql, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Invoice", false, "Eligible", false)]
    [InlineData("Invoice", true, "Eligible", true)]
    [InlineData("DebitNote", true, "Eligible", true)]
    [InlineData("CreditNote", true, "Eligible", false)]
    [InlineData("Invoice", true, "Ineligible17_5", false)]
    public async Task ItcDeadline_PreviewAndRecordingUseTheOrdinaryDateAsANonblockingWarning(
        string documentType, bool afterCutoff, string eligibility, bool warns)
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var year = BusinessDates.Today.Year - 1;
        var cutoff = new DateOnly(year, 11, 30);
        var payload = Bill(supplier, "OLD-1", Guid.NewGuid(), bookingDate: afterCutoff ? cutoff.AddDays(1) : cutoff,
            documentType: documentType, supplierDocumentDate: new DateOnly(year, 3, 31), itcEligibility: eligibility);

        var preview = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills/preview", payload));
        Assert.Equal(warns, preview.GetProperty("itcTimeBarred").GetBoolean());
        var posted = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", payload));
        var detail = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{posted.GetProperty("id").GetGuid()}"));
        Assert.Equal(warns, detail.GetProperty("itcTimeBarred").GetBoolean());
    }

    private sealed record BillReadCommand(string Sql, int[] NumericParameters);

    private sealed class BillReadCommands : DbCommandInterceptor
    {
        public ConcurrentQueue<BillReadCommand> Commands { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM supplier_bills", StringComparison.OrdinalIgnoreCase))
            {
                var values = command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value).OfType<int>().ToArray();
                Commands.Enqueue(new BillReadCommand(command.CommandText, values));
            }

            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Record_TwoDocumentsRaceForTheSameLot_OneWins()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var lot = await ReceivePurchaseOrderLotAsync(client, supplier);
        var responses = await Task.WhenAll(
            client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "INV-001", Guid.NewGuid(), lot: lot)),
            client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "INV-002", Guid.NewGuid(), lot: lot)));
        using var winner = Assert.Single(responses, r => r.IsSuccessStatusCode);
        using var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("SupplierBill.LotAlreadyBilled", await loser.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Record_ClosedBookingMonth_RefusesTheWrite()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var prior = BusinessDates.Today.AddMonths(-1);
        await JsonAsync(await client.PostAsJsonAsync($"/api/posting-periods/{prior:yyyy-MM}/close",
            new { operationKey = Guid.NewGuid().ToString(), reason = "Close the booking month" }));
        using var closed = await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "INV-001", Guid.NewGuid(), bookingDate: prior));
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
        Assert.Contains("PostingPeriod.Closed", await closed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Void_FromAClosedOriginalMonth_AppendsAReversalInTheOpenMonth()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var prior = BusinessDates.Today.AddMonths(-1);
        var bill = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "INV-0001", Guid.NewGuid(), bookingDate: prior)));
        var id = bill.GetProperty("id").GetGuid();
        await JsonAsync(await client.PostAsJsonAsync($"/api/posting-periods/{prior:yyyy-MM}/close",
            new { operationKey = Guid.NewGuid().ToString(), reason = "Close original bill month" }));

        var request = new { operationKey = Guid.NewGuid().ToString(), reason = "The supplier cancelled this invoice" };
        await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-bills/{id}/void", request));
        var replay = await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-bills/{id}/void", request));
        Assert.Equal(id, replay.GetProperty("id").GetGuid());
        using var services = _factory.Services.CreateScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.Database.SqlQuery<InwardPosting>($"""
            SELECT booking_date AS "Date", return_period AS "Period", taxable_value AS "Taxable", cgst AS "Cgst"
            FROM gst_inward_lines WHERE supplier_bill_id = {id} ORDER BY taxable_value DESC
            """).ToListAsync();
        var today = BusinessDates.Today;
        Assert.Equal(new[]
        {
            new InwardPosting(prior, prior.Year * 100 + prior.Month, 100m, 9m),
            new InwardPosting(today, today.Year * 100 + today.Month, -100m, -9m),
        }, rows);
    }

    private sealed record InwardPosting(DateOnly Date, int Period, decimal Taxable, decimal Cgst);

    private async Task<(HttpClient Client, Guid Supplier)> CreateSut(object? taxProfile = null)
    {
        var client = _factory.CreateClient();
        var registration = await JsonAsync(await client.EnrollAsync(new
        {
            email = $"bill-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "Owner",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
        }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", registration.GetProperty("accessToken").GetString());
        var shop = await JsonAsync(await client.PostAsJsonAsync("/api/shops", new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = taxProfile is null ? TestTaxProfile.NewGstin() : null,
            taxProfile = taxProfile ?? TestTaxProfile.Regular,
        }));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", shop.GetProperty("accessToken").GetString());
        var supplier = await JsonAsync(await client.PostAsJsonAsync("/api/suppliers", new
        {
            name = "Invoice supplier",
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            registrationType = "Regular",
            gstin = TestTaxProfile.NewGstin(),
            isActive = true,
        }));
        return (client, supplier.GetProperty("supplierId").GetGuid());
    }

    private static async Task<Guid> ReceivePurchaseOrderLotAsync(HttpClient client, Guid supplier, int quantity = 1)
    {
        var barcode = $"B-{Guid.NewGuid():N}";
        var intake = await JsonAsync(await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = $"Bill test item {barcode}",
            barcode,
            hsnCode = "1006",
            uom = "pcs",
            batchNumber = "Intake",
            quantity = 1,
            totalPurchaseCost = 100,
            mrp = 150,
            salesPrice = 120,
            supplierId = supplier,
        }));
        var itemId = intake.GetProperty("itemId").GetGuid();
        var draft = await JsonAsync(await client.PostAsJsonAsync("/api/purchase-orders", new
        {
            supplierId = supplier,
            lines = new[] { new { itemId, description = "PO goods", expectedQuantity = quantity, unitCost = 100 } },
        }));
        var order = draft.GetProperty("purchaseOrderId").GetGuid();
        var orderLine = draft.GetProperty("lines")[0].GetProperty("lineId").GetGuid();
        await JsonAsync(await client.PostAsJsonAsync($"/api/purchase-orders/{order}/place", new { }));
        await JsonAsync(await client.PostAsJsonAsync($"/api/purchase-orders/{order}/receipts", new
        {
            operationId = Guid.NewGuid(),
            lines = new[]
            {
                new
                {
                    clientLineId = Guid.NewGuid(), purchaseOrderLineId = orderLine, barcode, batchNumber = "PO-lot",
                    quantity, totalPurchaseCost = 100 * quantity, mrp = 150, salesPrice = 120,
                },
            },
        }));
        var detail = await JsonAsync(await client.GetAsync($"/api/purchase-orders/{order}"));
        return detail.GetProperty("receipts")[0].GetProperty("lines")[0].GetProperty("receiptValueId").GetGuid();
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static object Bill(Guid supplierId, string number, Guid key,
        decimal total = 118m, Guid? lot = null, DateOnly? bookingDate = null, int quantity = 1,
        string documentType = "Invoice", DateOnly? supplierDocumentDate = null, string itcEligibility = "Eligible") => new
#pragma warning restore IB1004
        {
            supplierId,
            documentType,
            supplierDocumentNumber = number,
            supplierDocumentDate = supplierDocumentDate ?? bookingDate ?? BusinessDates.Today,
            bookingDate,
            documentTotal = total,
            operationKey = key.ToString(),
            lines = new[]
            {
                new
                {
                    receiptValueId = lot,
                    description = "Goods", hsnSac = "1006", uqc = "NOS", quantity,
                    supplyClass = "Taxable", taxableValue = 100, ratePercent = 18,
                    itcEligibility, itcNature = "Inputs",
                },
            },
        };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
            return JsonSerializer.Deserialize<JsonElement>(body);
        }
    }
}
