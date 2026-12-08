using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ClosedXML.Excel;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class ExportJobsStreamingEndToEndTests : BusinessPostingPeriodTestBase
{
    private const string Period = "2026-10";

    private readonly PostgreSqlTestFixture _fixture;

    public ExportJobsStreamingEndToEndTests(PostgreSqlTestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AllEightStreamingProducers_RunEndToEndWithRealContentHeadersIdempotencyAndTenantIsolation()
    {
        using var shopA = await OpenShopAsync();
        shopA.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", shopA.Token);
        using var shopB = await OpenShopAsync();
        shopB.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", shopB.Token);
        var stock = await StockAsync(shopA);
        var buyerId = await AddRegisteredCustomerAsync(shopA);
        Clock.Set(Utc(2026, 10, 12, 10, 0));

        await SellAsync(shopA, stock, customerId: buyerId, paid: 118m);
        await SellAsync(shopA, stock);
        await SetTallyProfileAsync(shopA);

        Clock.Set(Utc(2026, 11, 18, 8, 0));
        await ImportGstr2bAsync(shopA);

        await VerifySalesAndProfitLossAsync(shopA);
        var tallyBatchJobId = await VerifyTallyExportsAndIdempotencyAsync(shopA);
        await VerifyGstExportsAsync(shopA);

        // Tenant isolation: Shop B cannot inspect or download Shop A's completed job.
        using var foreignGet = await SendAsync(shopB, HttpMethod.Get, $"/api/exports/jobs/{tallyBatchJobId:D}");
        Assert.Equal(HttpStatusCode.NotFound, foreignGet.StatusCode);
        using var foreignFile = await SendAsync(shopB, HttpMethod.Get, $"/api/exports/jobs/{tallyBatchJobId:D}/file");
        Assert.Equal(HttpStatusCode.NotFound, foreignFile.StatusCode);
    }

    [Fact]
    public async Task RealProducers_ExecuteUnderRestrictedRuntimeRoleWithWorkerSessionScope()
    {
        await using var factory = new ApiWebApplicationFactory(_fixture, runtimeIdentityOutsideRequests: true);
        await factory.InitializeAsync();

        using var clientA = CreateClient(factory);
        var (shopA, tokenA) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(clientA, "stream-rls-a");
        clientA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        using var clientB = CreateClient(factory);
        var (_, tokenB) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(clientB, "stream-rls-b");
        clientB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);

        await SetTallyProfileAsync(clientA, shopA);
        var today = BusinessDates.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var sales = await EnqueueRunAndDownloadAsync(
            factory,
            clientA,
            shopA,
            "rls-sales-xlsx",
            "Sales",
            new { format = "xlsx", level = "summary", startDate = today, endDate = today });
        AssertWorkbookContainsSheet(sales.Bytes, "Sales Summary");

        var pnl = await EnqueueRunAndDownloadAsync(
            factory,
            clientA,
            shopA,
            "rls-pnl-xlsx",
            "ProfitLoss",
            new { format = "xlsx", from = today, to = today });
        AssertWorkbookContainsSheet(pnl.Bytes, "Profit & Loss");

        var tally = await EnqueueRunAndDownloadAsync(
            factory,
            clientA,
            shopA,
            "rls-tally-all",
            "Tally",
            new { from = today, to = today, scope = "All" });
        var package = TallyImportXml.ReadPackage(tally.Bytes);
        Assert.NotNull(package.Masters.Root);
        Assert.NotNull(package.Vouchers.Root);

        using var foreignFile = await clientB.GetAsync($"/api/exports/jobs/{sales.JobId:D}/file");
        Assert.Equal(HttpStatusCode.NotFound, foreignFile.StatusCode);
    }

    private async Task VerifySalesAndProfitLossAsync(Shop shop)
    {
        var salesSummary = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-sales-summary-xlsx",
            "Sales",
            new { format = "xlsx", level = "summary", startDate = "2026-10-01", endDate = "2026-10-31" });
        AssertWorkbookContainsSheet(salesSummary.Bytes, "Sales Summary", expectDataRows: true);

        var salesLines = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-sales-lines-xlsx",
            "Sales",
            new { format = "xlsx", level = "line-items", startDate = "2026-10-01", endDate = "2026-10-31" });
        AssertWorkbookContainsSheet(salesLines.Bytes, "Sales Line Items", expectDataRows: true);

        var salesPdf = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-sales-pdf",
            "Sales",
            new { format = "pdf", level = "summary", startDate = "2026-10-01", endDate = "2026-10-31" });
        AssertPdfSignature(salesPdf.Bytes);

        var pnl = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-pnl-xlsx",
            "ProfitLoss",
            new { format = "xlsx", from = "2026-10-01", to = "2026-10-31" });
        AssertWorkbookContainsSheet(pnl.Bytes, "Profit & Loss", expectDataRows: true);
    }

    private async Task<Guid> VerifyTallyExportsAndIdempotencyAsync(Shop shop)
    {
        var untracked = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-tally-untracked",
            "Tally",
            new { from = "2026-10-01", to = "2026-10-31", scope = "All" });
        Assert.False(untracked.Headers.ContainsKey("X-Tally-Batch-Id"));
        Assert.True(int.Parse(untracked.Headers["X-Tally-Master-Count"], CultureInfo.InvariantCulture) > 0);
        Assert.True(int.Parse(untracked.Headers["X-Tally-Voucher-Count"], CultureInfo.InvariantCulture) > 0);
        var untrackedPackage = TallyImportXml.ReadPackage(untracked.Bytes);
        Assert.NotEmpty(untrackedPackage.Vouchers.Descendants("VOUCHER"));

        var batch = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-tally-batch",
            "TallyBatch",
            new { from = "2026-10-01", to = "2026-10-31", scope = "All", mode = "OnlyNew" });
        var batchId = batch.Headers["X-Tally-Batch-Id"];
        Assert.Equal(batch.JobId.ToString("D"), batchId);
        Assert.True(int.Parse(batch.Headers["X-Tally-Master-Count"], CultureInfo.InvariantCulture) > 0);
        Assert.True(int.Parse(batch.Headers["X-Tally-Voucher-Count"], CultureInfo.InvariantCulture) > 0);

        using var batchFile = await SendAsync(shop, HttpMethod.Get, $"/api/exports/tally/batches/{batchId}/file");
        Assert.Equal(HttpStatusCode.OK, batchFile.StatusCode);
        Assert.Equal(batch.Bytes, await batchFile.Content.ReadAsByteArrayAsync());

        using var history = await SendAsync(shop, HttpMethod.Get, "/api/exports/tally/batches");
        history.EnsureSuccessStatusCode();
        var historyJson = await history.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(
            historyJson.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetString() == batchId);

        await VerifyTallyBatchRetryIdempotencyAsync(shop, batch.JobId, batch.Bytes);

        var opening = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-tally-opening",
            "TallyOpeningBalances",
            new { asOf = "2026-10-31" });
        Assert.Equal(opening.JobId.ToString("D"), opening.Headers["X-Tally-Batch-Id"]);
        Assert.True(int.Parse(opening.Headers["X-Tally-Master-Count"], CultureInfo.InvariantCulture) > 0);
        var xml = XDocument.Parse(Encoding.UTF8.GetString(opening.Bytes));
        Assert.Equal("ENVELOPE", xml.Root?.Name.LocalName);

        return batch.JobId;
    }

    private async Task VerifyTallyBatchRetryIdempotencyAsync(Shop shop, Guid jobId, byte[] expectedBytes)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var job = await db.ExportJobs.AsNoTracking().SingleAsync(row => row.Id == jobId);
        var workerScope = scope.ServiceProvider.GetRequiredService<IWorkerSessionScope>();
        workerScope.Enter(job.RequestedBy, shop.ShopId);

        var producer = scope.ServiceProvider
            .GetServices<IExportStreamingProducer>()
            .Single(candidate => candidate.Kind == ExportJobKind.TallyBatch);
        var context = new ExportJobExecutionContext(
            job.Id,
            job.ShopId,
            job.RequestedBy,
            job.Kind,
            job.ParametersJson,
            job.CreatedAt);

        using var replayStream = new MemoryStream();
        var replayed = await producer.ProduceAsync(context, replayStream, CancellationToken.None);
        Assert.False(replayed.IsError);
        Assert.Equal(expectedBytes, replayStream.ToArray());

        var batchCount = await db.Set<Domain.Entities.TallyExportBatch>()
            .AsNoTracking()
            .CountAsync(row => row.ShopId == shop.ShopId && row.Id == jobId);
        Assert.Equal(1, batchCount);
    }

    private async Task VerifyGstExportsAsync(Shop shop)
    {
        using var gstr1SummaryResp = await SendAsync(shop, HttpMethod.Get, $"/api/gst-returns/gstr1/{Period}/gstr1");
        gstr1SummaryResp.EnsureSuccessStatusCode();
        var expectedGstr1Hash = (await gstr1SummaryResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("figuresHash")
            .GetString()!;

        var gstr1Json = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-gstr1-json",
            "Gstr1",
            new { returnType = "gstr1", period = Period, format = "json" });
        Assert.Equal(expectedGstr1Hash, gstr1Json.Headers["X-Gst-Figures-Hash"]);
        var parsedGstr1 = JsonElement.Parse(gstr1Json.Bytes);
        Assert.Equal("102026", parsedGstr1.GetProperty("fp").GetString());
        Assert.Equal(1, parsedGstr1.GetProperty("b2b").GetArrayLength());

        var gstr1Xlsx = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-gstr1-xlsx",
            "Gstr1",
            new { returnType = "gstr1", period = Period, format = "xlsx" });
        Assert.Equal(expectedGstr1Hash, gstr1Xlsx.Headers["X-Gst-Figures-Hash"]);
        using (var wb = new XLWorkbook(new MemoryStream(gstr1Xlsx.Bytes)))
        {
            Assert.Equal(9, wb.Worksheets.Count);
            Assert.True(wb.Worksheets.Contains("b2b,sez,de"));
        }

        var gstr2b = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-gstr2b-reconciliation",
            "Gstr2b",
            new { period = Period, kind = "reconciliation", format = "xlsx" });
        AssertWorkbookContainsSheet(gstr2b.Bytes, "Summary", expectDataRows: true);
        AssertWorkbookContainsSheet(gstr2b.Bytes, "IMS advice", expectDataRows: true);

        using var gstr3bResp = await SendAsync(shop, HttpMethod.Get, $"/api/gst-returns/gstr3b?period={Period}");
        gstr3bResp.EnsureSuccessStatusCode();
        var expectedGstr3bHash = (await gstr3bResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("current")
            .GetProperty("figuresHash")
            .GetString()!;

        var gstr3bXlsx = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-gstr3b-xlsx",
            "Gstr3b",
            new { period = Period, format = "xlsx", view = "current" });
        Assert.Equal(expectedGstr3bHash, gstr3bXlsx.Headers["X-Gst-Figures-Hash"]);
        AssertWorkbookHasSheets(gstr3bXlsx.Bytes);

        var gstr3bPdf = await EnqueueRunAndDownloadAsync(
            shop,
            "e2e-gstr3b-pdf",
            "Gstr3b",
            new { period = Period, format = "pdf", view = "current" });
        Assert.Equal(expectedGstr3bHash, gstr3bPdf.Headers["X-Gst-Figures-Hash"]);
        AssertPdfSignature(gstr3bPdf.Bytes);
    }

    private Task<DownloadedExport> EnqueueRunAndDownloadAsync(
        Shop shop,
        string operationKey,
        string kind,
        object parameters) =>
        EnqueueRunAndDownloadAsync(_factory, shop.Client, shop.ShopId, operationKey, kind, parameters);

    private static async Task<DownloadedExport> EnqueueRunAndDownloadAsync(
        ApiWebApplicationFactory factory,
        HttpClient client,
        Guid shopId,
        string operationKey,
        string kind,
        object parameters)
    {
        using var enqueue = await client.PostAsJsonAsync(
            "/api/exports/jobs",
            new { operationKey, kind, parameters });
        var enqueueBody = await enqueue.Content.ReadAsStringAsync();
        Assert.True(enqueue.StatusCode == HttpStatusCode.Accepted, $"{kind}: {enqueueBody}");
        var jobId = JsonElement.Parse(enqueueBody).GetProperty("id").GetGuid();

        await using (var claimScope = factory.Services.CreateAsyncScope())
        {
            var claimer = claimScope.ServiceProvider.GetRequiredService<ExportJobClaimer>();
            Assert.True(await claimer.TryClaimSpecificAsync(shopId, jobId, CancellationToken.None));
        }

        await using (var runScope = factory.Services.CreateAsyncScope())
        {
            var runner = runScope.ServiceProvider.GetRequiredService<IExportJobRunner>();
            await runner.RunClaimedJobAsync(shopId, jobId, CancellationToken.None);
        }

        using var statusResponse = await client.GetAsync($"/api/exports/jobs/{jobId:D}");
        statusResponse.EnsureSuccessStatusCode();
        var status = await statusResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Completed", status.GetProperty("state").GetString());
        Assert.True(status.GetProperty("canDownload").GetBoolean());
        var expectedSha = status.GetProperty("contentSha256").GetString()!;

        using var fileResponse = await client.GetAsync($"/api/exports/jobs/{jobId:D}/file");
        Assert.Equal(HttpStatusCode.OK, fileResponse.StatusCode);
        var bytes = await fileResponse.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(bytes);

        var actualSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        Assert.Equal(expectedSha, actualSha);
        Assert.Equal(expectedSha, fileResponse.Headers.GetValues("X-Export-Sha256").Single());

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in fileResponse.Headers)
        {
            headers[header.Key] = string.Join(",", header.Value);
        }

        return new DownloadedExport(jobId, bytes, headers);
    }

    private async Task ImportGstr2bAsync(Shop shop)
    {
        var gstin = await ScalarAsync<string>("SELECT gst_number FROM shops WHERE id = @id", ("id", shop.ShopId));
        var statement = JsonSerializer.SerializeToElement(new
        {
            data = new
            {
                gstin,
                rtnprd = "102026",
                version = "1.0",
                gendt = "14-11-2026",
                docdata = new
                {
                    b2b = new[]
                    {
                        new
                        {
                            ctin = TestTaxProfile.NewGstin(),
                            trdnm = "Streaming Supplier",
                            inv = new[]
                            {
                                new
                                {
                                    inum = "SUP/0001",
                                    dt = "18-10-2026",
                                    val = 118m,
                                    pos = "29",
                                    rev = "N",
                                    itcavl = "Y",
                                    txval = 100m,
                                    igst = 0m,
                                    cgst = 9m,
                                    sgst = 9m,
                                    cess = 0m,
                                },
                            },
                        },
                    },
                },
            },
        });

        using var response = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/gst-returns/gstr2b/imports",
            new { operationId = Guid.NewGuid().ToString(), period = Period, format = "json", document = statement });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<Guid> AddRegisteredCustomerAsync(Shop shop)
    {
        var buyerGstin = TestTaxProfile.NewGstin();
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "Streaming B2B Buyer",
            phoneNumber = $"+91{Random.Shared.NextInt64(7_000_000_000, 9_999_999_999)}",
            address = "10 Residency Road",
            gstin = buyerGstin,
            stateCode = buyerGstin[..2],
            isActive = true,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        return JsonElement.Parse(content).GetProperty("customerId").GetGuid();
    }

    private static Task SetTallyProfileAsync(Shop shop) => SetTallyProfileAsync(shop.Client, shop.ShopId);

    private static async Task SetTallyProfileAsync(HttpClient client, Guid shopId)
    {
        using var response = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-profile",
            new
            {
                companyName = "Streaming Tally QA",
                invoiceMode = "AccountsOnly",
                walkInHandling = "CashLedger",
                salesLedgerMode = "Single",
                defaultGodownName = "Main Location",
                voucherTypeNames = new Dictionary<string, string>(),
                version = 0,
            });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static void AssertWorkbookContainsSheet(byte[] bytes, string sheetName, bool expectDataRows = false)
    {
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        Assert.True(workbook.Worksheets.Contains(sheetName), $"Missing worksheet '{sheetName}'.");
        if (expectDataRows)
        {
            Assert.NotEmpty(workbook.Worksheet(sheetName).RowsUsed());
        }
    }

    private static void AssertWorkbookHasSheets(byte[] bytes)
    {
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        Assert.NotEmpty(workbook.Worksheets);
    }

    private static void AssertPdfSignature(byte[] bytes)
    {
        Assert.True(bytes.Length > 8);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
    }

    private static HttpClient CreateClient(ApiWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

    private sealed record DownloadedExport(Guid JobId, byte[] Bytes, Dictionary<string, string> Headers);
}
