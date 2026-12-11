using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class GstOutwardLedgerTests(PostgreSqlTestFixture fixture)
#pragma warning restore CA1506
    : SalesControllerTestBase(fixture)
{
    private const string ValidKarnatakaGstin = "29AAPFU0939F1ZR";
    private readonly PostgreSqlTestFixture _fixture = fixture;

    [Fact]
    public async Task OnlineSale_ProjectsOutwardLinesAtomically_AndRollsBackOnTillFailure()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(client, ownerToken, barcode, "B-LEDGER-1", 10m, hsnCode: "8471");
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        using var okResponse = await RecordSaleAsync(client, ownerToken, barcode, "B-LEDGER-1", batchId);
        Assert.Equal(HttpStatusCode.Created, okResponse.StatusCode);
        var saleBody = await okResponse.Content.ReadFromJsonAsync<JsonElement>();
        var saleId = saleBody.GetProperty("saleId").GetGuid();
        var sellerGstin = saleBody.GetProperty("document").GetProperty("seller").GetProperty("gstin").GetString();

        await using (var db = CreateMigratorDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {shopId.ToString()}, true)");
            var lines = await db.GstOutwardLines.AsNoTracking().Where(l => l.SaleId == saleId).ToListAsync();
            await tx.RollbackAsync();

            var line = Assert.Single(lines);
            Assert.Equal(shopId, line.ShopId);
            Assert.Equal(sellerGstin, line.Gstin);
            Assert.Equal(TaxRegime.Regular, line.SellerTaxRegime);
            Assert.Equal(GstDocumentKind.Invoice, line.DocKind);
            Assert.Equal(GstLedgerEntryKind.Original, line.EntryKind);
            Assert.Null(line.ReversesLineId);
            Assert.Equal(GstReturnMonth.Of(BusinessDates.Today).Value, line.ReturnPeriod);
            Assert.Equal(100m, line.TaxableValue);
            Assert.Equal(9m, line.Cgst);
            Assert.Equal(9m, line.SgstUtgst);
            Assert.Equal(0m, line.Igst);
            Assert.Equal(118m, line.InvoiceValue);
        }

        // Passing an unknown till session fails after the sale is staged; neither sale nor ledger rows may persist.
        using var failedResponse = await RecordSaleAsync(
            client,
            ownerToken,
            barcode,
            "B-LEDGER-1",
            batchId,
            tillSessionId: Guid.NewGuid());
        Assert.False(failedResponse.IsSuccessStatusCode);

        await using (var db = CreateMigratorDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {shopId.ToString()}, true)");
            Assert.Equal(1, await db.Sales.CountAsync(s => s.ShopId == shopId));
            Assert.Equal(1, await db.GstOutwardLines.CountAsync(l => l.ShopId == shopId));
            await tx.RollbackAsync();
        }
    }

    [Fact]
    public async Task OfflineSync_ProjectsBuildableDocument_AndListsUndocumentedSaleInGaps()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(client, ownerToken, barcode, "B-OFF-LEDGER", 10m, hsnCode: "8471");
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        var lease = await ReserveInvoiceLeaseAsync(client, ownerToken, deviceId: "device-ledger-1");
        var prefix = lease.GetProperty("prefix").GetString()!;
        var padding = lease.GetProperty("numberPadding").GetInt32();
        var start = lease.GetProperty("rangeStart").GetInt32();
        var soldAt = DateTimeOffset.UtcNow;

        var invOk = FormatInvoiceNumber(prefix, start, padding);
        var invNoHsn = FormatInvoiceNumber(prefix, start + 1, padding);

        using var syncOk = await PostOfflineSyncAsync(client, ownerToken, "device-ledger-1", invOk, soldAt, barcode, batchId, "8471");
        syncOk.EnsureSuccessStatusCode();
        var okSaleId = (await syncOk.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("results")[0].GetProperty("saleId").GetGuid();

        using var syncUndocumented = await PostOfflineSyncAsync(
            client,
            ownerToken,
            "device-ledger-1",
            invNoHsn,
            soldAt,
            barcode,
            batchId,
            deviceHsn: null);
        syncUndocumented.EnsureSuccessStatusCode();
        var undocSaleId = (await syncUndocumented.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("results")[0].GetProperty("saleId").GetGuid();

        Guid expectedReviewIssueId;
        await using (var db = CreateMigratorDb())
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {shopId.ToString()}, true)");
            Assert.Equal(1, await db.GstOutwardLines.CountAsync(l => l.SaleId == okSaleId));
            Assert.Equal(0, await db.GstOutwardLines.CountAsync(l => l.SaleId == undocSaleId));
            var issue = await db.ReconciliationIssues.SingleAsync(
                i => i.ShopId == shopId && i.SaleId == undocSaleId && i.IssueType == ReconciliationIssueType.DocumentReview);
            expectedReviewIssueId = issue.Id;
            await tx.RollbackAsync();
        }

        var month = BusinessDates.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        using var gapsReq = new HttpRequestMessage(HttpMethod.Get, $"/api/gst/outward-ledger/gaps?from={month}&to={month}");
        gapsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var gapsResp = await client.SendAsync(gapsReq);
        Assert.Equal(HttpStatusCode.OK, gapsResp.StatusCode);

        var gaps = await gapsResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, gaps.GetProperty("unprojectedSales").GetInt32());
        var undoc = Assert.Single(gaps.GetProperty("undocumented").EnumerateArray());
        Assert.Equal(undocSaleId, undoc.GetProperty("saleId").GetGuid());
        Assert.Equal(invNoHsn, undoc.GetProperty("invoiceNumber").GetString());
        Assert.Equal(expectedReviewIssueId, undoc.GetProperty("reviewIssueId").GetGuid());
        Assert.Equal("Invoice.HsnRequired", undoc.GetProperty("reasonCode").GetString());
    }

    [Fact]
    public async Task ImmutabilityTrigger_RejectsUpdateDeleteAndTruncateWithSqlState23514()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        var barcode = UniqueBarcode();
        var inbound = await AddInventoryAsync(client, ownerToken, barcode, "B-IMMUT", 5m, hsnCode: "8471");
        var batchId = inbound.GetProperty("inventoryBatchId").GetGuid();

        using var created = await RecordSaleAsync(client, ownerToken, barcode, "B-IMMUT", batchId);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saleId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("saleId").GetGuid();

        await using (var runtime = new NpgsqlConnection(_factory.RuntimeConnectionString))
        {
            await runtime.OpenAsync();
            await using var setScope = new NpgsqlCommand(
                "SELECT set_config('app.active_shop_id', @shop, false)",
                runtime);
            setScope.Parameters.AddWithValue("shop", shopId.ToString());
            await setScope.ExecuteNonQueryAsync();

            await using var update = new NpgsqlCommand(
                "UPDATE public.gst_outward_lines SET taxable_value = 1 WHERE sale_id = @sale",
                runtime);
            update.Parameters.AddWithValue("sale", saleId);
            var updateEx = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, updateEx.SqlState);

            await using var delete = new NpgsqlCommand(
                "DELETE FROM public.gst_outward_lines WHERE sale_id = @sale",
                runtime);
            delete.Parameters.AddWithValue("sale", saleId);
            var deleteEx = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, deleteEx.SqlState);

            await using var runtimeTruncate = new NpgsqlCommand("TRUNCATE TABLE public.gst_outward_lines", runtime);
            var runtimeTruncateEx = await Assert.ThrowsAsync<PostgresException>(() => runtimeTruncate.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, runtimeTruncateEx.SqlState);
        }

        await using (var migrator = new NpgsqlConnection(_factory.MigratorConnectionString))
        {
            await migrator.OpenAsync();
            await using var truncate = new NpgsqlCommand("TRUNCATE TABLE public.gst_outward_lines", migrator);
            var truncateEx = await Assert.ThrowsAsync<PostgresException>(() => truncate.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, truncateEx.SqlState);
        }
    }

    [Fact]
    public async Task Backfill_IsIdempotent_ClearsUnprojectedGaps_AndUniqueIndexBlocksDuplicates()
    {
        using var client = CreateClient();
        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);
        var actorId = OfflineIssuer.Of(ownerToken);

        var saleId = await SeedUnprojectedSaleViaSqlAsync(shopId, actorId, BusinessDates.Today);
        var month = BusinessDates.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        var gapsBefore = await GetGapsAsync(client, ownerToken, month, month);
        Assert.Equal(1, gapsBefore.GetProperty("unprojectedSales").GetInt32());

        var firstRun = await PostBackfillAsync(client, ownerToken);
        Assert.Equal(HttpStatusCode.OK, firstRun.StatusCode);
        var firstBody = await firstRun.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, firstBody.GetProperty("salesProjected").GetInt32());
        Assert.Equal(1, firstBody.GetProperty("linesWritten").GetInt32());
        Assert.False(firstBody.GetProperty("moreRemaining").GetBoolean());

        var secondRun = await PostBackfillAsync(client, ownerToken);
        Assert.Equal(HttpStatusCode.OK, secondRun.StatusCode);
        var secondBody = await secondRun.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, secondBody.GetProperty("salesProjected").GetInt32());
        Assert.Equal(0, secondBody.GetProperty("linesWritten").GetInt32());
        Assert.False(secondBody.GetProperty("moreRemaining").GetBoolean());

        var gapsAfter = await GetGapsAsync(client, ownerToken, month, month);
        Assert.Equal(0, gapsAfter.GetProperty("unprojectedSales").GetInt32());

        // Duplicate (sale_id, line_number) must fail on ux_gst_outward_lines_sale_line.
        await using var conn = new NpgsqlConnection(_factory.MigratorConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var setScope = new NpgsqlCommand("SELECT set_config('app.active_shop_id', @shop, true)", conn, tx))
        {
            setScope.Parameters.AddWithValue("shop", shopId.ToString());
            await setScope.ExecuteNonQueryAsync();
        }

        await using var dupInsert = new NpgsqlCommand(
            """
            INSERT INTO public.gst_outward_lines
                (id, shop_id, gstin, seller_tax_regime, doc_kind, entry_kind, reverses_line_id, doc_type,
                 doc_series, doc_number, doc_date, return_period, fiscal_year_start, sale_id, sale_return_id,
                 original_doc_number, original_doc_date, buyer_gstin, buyer_state_code, buyer_reg_type,
                 place_of_supply, is_interstate, reverse_charge, line_number, supply_class, needs_class_review,
                 hsn_sac, uqc, quantity, rate_percent, taxable_value, igst, cgst, sgst_utgst, cess,
                 is_union_territory_tax, invoice_value, snapshot_version, created_at)
            SELECT
                gen_random_uuid(), shop_id, gstin, seller_tax_regime, doc_kind, entry_kind, reverses_line_id, doc_type,
                doc_series, doc_number, doc_date, return_period, fiscal_year_start, sale_id, sale_return_id,
                original_doc_number, original_doc_date, buyer_gstin, buyer_state_code, buyer_reg_type,
                place_of_supply, is_interstate, reverse_charge, line_number, supply_class, needs_class_review,
                hsn_sac, uqc, quantity, rate_percent, taxable_value, igst, cgst, sgst_utgst, cess,
                is_union_territory_tax, invoice_value, snapshot_version, now()
            FROM public.gst_outward_lines
            WHERE sale_id = @sale
            LIMIT 1
            """,
            conn,
            tx);
        dupInsert.Parameters.AddWithValue("sale", saleId);
        var dupEx = await Assert.ThrowsAsync<PostgresException>(() => dupInsert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, dupEx.SqlState);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Gaps_ValidatesMonthRange_AndSuspendedShopAllowsGapsButRefusesBackfill()
    {
        var clock = new TestClock(EntitlementSnapshotsV1.Instant(TimeProvider.System));
        using var host = new ApiWebApplicationFactory(
            _fixture,
            runtimeIdentityOutsideRequests: true,
            clock: clock);
        await host.InitializeAsync();
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var token = await RegisterAsync(client);
        var ownerToken = await CreateShopAsync(client, token);
        var shopId = await GetShopIdFromTokenAsync(client, ownerToken);

        using var badRangeReq = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/gst/outward-ledger/gaps?from=2026-05&to=2026-04");
        badRangeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var badRangeResp = await client.SendAsync(badRangeReq);
        Assert.Equal(HttpStatusCode.BadRequest, badRangeResp.StatusCode);
        var badRangeBody = await badRangeResp.Content.ReadAsStringAsync();
        Assert.Contains("Choose months as yyyy-MM", badRangeBody, StringComparison.Ordinal);

        await BindAndApplyTradingSuspensionAsync(host, clock, shopId);

        var month = BusinessDates.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        using var gapsReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/gst/outward-ledger/gaps?from={month}&to={month}");
        gapsReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        using var gapsResp = await client.SendAsync(gapsReq);
        Assert.Equal(HttpStatusCode.OK, gapsResp.StatusCode);

        using var backfillResp = await PostBackfillAsync(client, ownerToken);
        Assert.Equal(HttpStatusCode.Forbidden, backfillResp.StatusCode);
    }
}
