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

public sealed partial class GstOutwardLedgerTests
{
    private ApplicationDbContext CreateMigratorDb(string? connectionString = null) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString ?? _factory.MigratorConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    private async Task<Guid> SeedUnprojectedSaleViaSqlAsync(Guid shopId, Guid actorId, DateOnly businessDate)
    {
        var saleId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var docJson = SerializeUnprojectedInvoice(businessDate, now);

        await using var conn = new NpgsqlConnection(_factory.MigratorConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var insert = await PrepareScopedSalesInsertAsync(shopId, conn, tx);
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

    private static string SerializeUnprojectedInvoice(DateOnly businessDate, DateTimeOffset now)
    {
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
        return docJson;
    }

    private static async Task<NpgsqlCommand> PrepareScopedSalesInsertAsync(
        Guid shopId,
        NpgsqlConnection conn,
        NpgsqlTransaction tx)
    {
        await using (var setScope = new NpgsqlCommand("SELECT set_config('app.active_shop_id', @shop, true)", conn, tx))
        {
            setScope.Parameters.AddWithValue("shop", shopId.ToString());
            await setScope.ExecuteNonQueryAsync();
        }

        var insert = new NpgsqlCommand(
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
        return insert;
    }

    private static async Task<JsonElement> GetGapsAsync(HttpClient client, string token, string from, string to)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/gst/outward-ledger/gaps?from={from}&to={to}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<HttpResponseMessage> PostBackfillAsync(HttpClient client, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/gst/outward-ledger/backfill");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(req);
    }

    private static async Task<HttpResponseMessage> RecordSaleAsync(
        HttpClient client,
        string token,
        string barcode,
        string batchNumber,
        Guid batchId,
        Guid? tillSessionId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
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
        return await client.SendAsync(request);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task<HttpResponseMessage> PostOfflineSyncAsync(
        HttpClient client,
        string token,
        string deviceId,
        string invoiceNumber,
        DateTimeOffset soldAt,
        string barcode,
        Guid batchId,
        string? deviceHsn)
#pragma warning restore IB1004
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/sales/offline-sync");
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
        return await client.SendAsync(req);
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
