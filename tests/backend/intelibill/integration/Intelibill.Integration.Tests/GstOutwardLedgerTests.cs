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

[Collection("Integration Tests")]
public sealed class GstOutwardLedgerTests(PostgreSqlTestFixture fixture)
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

    private ApplicationDbContext CreateMigratorDb(string? connectionString = null) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString ?? _factory.MigratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    private async Task<Guid> SeedUnprojectedSaleViaSqlAsync(Guid shopId, Guid actorId, DateOnly businessDate)
    {
        var saleId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var fiscalYearStart = FiscalYear.ForBusinessDate(businessDate).StartYear;
        var docJson = JsonSerializer.Serialize(new
        {
            version = 3,
            documentType = "TaxInvoice",
            issuedAt = now,
            businessDate = businessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            fiscalYearStart,
            seriesCode = "A",
            number = "A/2627/009999",
            seller = new
            {
                legalName = "Test Shop Pvt Ltd",
                tradeName = "Test Shop",
                address = "42 MG Road",
                stateCode = "29",
                stateName = "Karnataka",
                gstin = ValidKarnatakaGstin,
                taxRegime = "Regular",
            },
            buyer = new
            {
                name = "Walk-in",
                phone = (string?)null,
                address = (string?)null,
                gstin = (string?)null,
                stateCode = (string?)null,
                stateName = (string?)null,
            },
            placeOfSupplyStateCode = "29",
            placeOfSupplyStateName = "Karnataka",
            isInterstate = false,
            reverseCharge = false,
            lines = new[]
            {
                new
                {
                    lineNumber = 1,
                    description = "Legacy Backfill Item",
                    hsnOrSac = "8471",
                    uom = "NOS",
                    quantity = 1m,
                    unitPrice = 100m,
                    discountAmount = 0m,
                    taxableValue = 100m,
                    taxRatePercent = 18m,
                    isExempt = false,
                    taxComponents = new[]
                    {
                        new { kind = "Cgst", ratePercent = 9m, taxableBase = 100m, amount = 9m },
                        new { kind = "Sgst", ratePercent = 9m, taxableBase = 100m, amount = 9m },
                    },
                    lineTotal = 118m,
                    supplyClass = "Taxable",
                },
            },
            totals = new
            {
                taxableValue = 100m,
                exemptValue = 0m,
                components = new[]
                {
                    new { kind = "Cgst", ratePercent = 9m, taxableBase = 100m, amount = 9m },
                    new { kind = "Sgst", ratePercent = 9m, taxableBase = 100m, amount = 9m },
                },
                totalTax = 18m,
                roundingAdjustment = 0m,
                invoiceTotal = 118m,
            },
            declarations = Array.Empty<string>(),
            signatureMode = "AuthorisedSignatory",
            taxCalculation = "component-split/1",
        });

        await using var conn = new NpgsqlConnection(_factory.MigratorConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using (var setScope = new NpgsqlCommand("SELECT set_config('app.active_shop_id', @shop, true)", conn, tx))
        {
            setScope.Parameters.AddWithValue("shop", shopId.ToString());
            await setScope.ExecuteNonQueryAsync();
        }

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO public.sales
                (id, shop_id, actor_user_id, idempotency_key, request_hash, warnings, invoice_number, source,
                 payment_method, sold_at, business_date, business_time_zone, paid_amount, due_amount,
                 subtotal_before_discount, total_before_discount, total_discount_amount, total_amount,
                 total_tax_amount, sale_discount_override_type, sale_discount_override_value,
                 credit_note_applied_amount, invoice_document, status, created_at)
            VALUES
                (@id, @shop, @actor, @idem, 'HASH', ARRAY[]::text[], 'A/2627/009999', 0,
                 0, @now, @bdate, 'Asia/Kolkata', 118, 0,
                 100, 118, 0, 118,
                 18, 0, 0,
                 0, @doc::jsonb, 0, @now)
            """,
            conn,
            tx);
        insert.Parameters.AddWithValue("id", saleId);
        insert.Parameters.AddWithValue("shop", shopId);
        insert.Parameters.AddWithValue("actor", actorId);
        insert.Parameters.AddWithValue("idem", $"backfill-seed-{saleId:N}");
        insert.Parameters.AddWithValue("now", now);
        insert.Parameters.AddWithValue("bdate", businessDate);
        insert.Parameters.AddWithValue("doc", docJson);
        await insert.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return saleId;
    }

    private static async Task<JsonElement> GetGapsAsync(HttpClient client, string token, string from, string to)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/gst/outward-ledger/gaps?from={from}&to={to}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> PostBackfillAsync(HttpClient client, string token)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/gst/outward-ledger/backfill");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(req);
    }

    private static Task<HttpResponseMessage> RecordSaleAsync(
        HttpClient client,
        string token,
        string barcode,
        string batchNumber,
        Guid batchId,
        Guid? tillSessionId = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            idempotencyKey = Guid.NewGuid().ToString("N"),
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
            till = tillSessionId is { } sessionId ? new { sessionId } : null,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber,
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
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PostOfflineSyncAsync(
        HttpClient client,
        string token,
        string deviceId,
        string invoiceNumber,
        DateTimeOffset soldAt,
        string barcode,
        Guid batchId,
        string? deviceHsn)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(new
        {
            deviceId,
            sales = new[]
            {
                new
                {
                    clientSaleId = $"offline-{Guid.NewGuid():N}",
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
                    issuedByUserId = OfflineIssuer.Of(token),
                    items = new[]
                    {
                        new
                        {
                            barcode,
                            batchNumber = "B-OFF-LEDGER",
                            itemName = "Test Item",
                            hsnCode = deviceHsn,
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
        });
        return client.SendAsync(req);
    }

    private async Task BindAndApplyTradingSuspensionAsync(
        ApiWebApplicationFactory host,
        TestClock clock,
        Guid shopId)
    {
        var now = clock.Now;
        var accountId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var termId = Guid.NewGuid();

        await using (var db = CreateMigratorDb(host.MigratorConnectionString))
        {
            var membership = await db.ShopMemberships.SingleAsync(m => m.ShopId == shopId);
            foreach (var kind in new[] { "Granted", "Accepted" })
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO public.shop_affiliation_consent_events (id, shop_id, account_id, request_id,
                        actor_id, membership_id, authority_version, operation_key, kind, recorded_at, term_id,
                        shop_name, owner_name, request_expires_at)
                    VALUES ({Guid.NewGuid()}, {shopId}, {accountId}, {requestId},
                        {membership.UserId}, {membership.Id}, {membership.AuthorityVersion}, {Guid.NewGuid()}, {kind}, {now},
                        {termId}, {"Shop suspended"}, {"Owner"}, {now.AddDays(15)})
                    """);
            }
        }

        var snapshot = new EntitlementSnapshotV1(
            1,
            EntitlementSnapshotsV1.PolicyVersion,
            Guid.NewGuid(),
            accountId,
            shopId,
            requestId,
            new(1, now, "Trading", null),
            new(1, now, "Active", termId, "Paid", now.AddDays(-1), now.AddDays(30), now.AddDays(30), 2, 3));
        var body = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var proof = new VerifiedServiceAssertion(
            Guid.NewGuid(),
            "test-key",
            "test-public-key",
            now,
            now.AddMinutes(1),
            SignedServiceAssertion.Digest(body),
            "fixture-verified-assertion");

        await using (var runtimeDb = CreateMigratorDb(RestrictedRuntimeRole.ConnectionStringFor(host.MigratorConnectionString)))
        {
            var fence = new ShopLicenceFence(runtimeDb, new LicenceActionPolicy(), clock);
            var applied = await new EntitlementProjectionStore(runtimeDb, clock, fence)
                .ApplyAsync(snapshot, body, proof, CancellationToken.None);
            Assert.False(applied.IsError);
        }

        await using (var db = CreateMigratorDb(host.MigratorConnectionString))
        {
            Assert.Equal(1, await db.Database.ExecuteSqlAsync($"""
                UPDATE public.shop_license_states SET enforcement_activated_at = {now}
                WHERE shop_id = {shopId}
                """));
        }
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private long _ticks = now.UtcTicks;

        public DateTimeOffset Now
        {
            get => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _ticks, value.UtcTicks);
        }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
