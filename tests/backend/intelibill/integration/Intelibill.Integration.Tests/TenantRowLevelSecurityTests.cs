using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Intelibill.Integration.Tests;

/// <summary>
/// What the boundary is for: a query or a write that forgets its own
/// <c>shop_id</c> predicate must come back empty or be refused, rather than
/// reaching another merchant's stock, sales, ledgers or money. Every
/// assertion here runs as the restricted runtime role with a real shop
/// context, and the before/after state is read through the owner identity so
/// a denied write is proved to have changed nothing.
/// </summary>
[Collection("Integration Tests")]
public sealed partial class TenantRowLevelSecurityTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private const string SharedPassword = "Pass123!Aa";

    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public ValueTask InitializeAsync() => _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static string UniquePhone() => $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}";

    internal static async Task<(Guid ShopId, string AccessToken)> CreateShopWithTokenAsync(HttpClient client, string prefix)
    {
        var enrolled = await client.EnrollAsync(new
        {
            email = $"rls-tenant-{prefix}-{Guid.NewGuid():N}@test.com",
            password = SharedPassword,
            firstName = "Verified",
            lastName = "Account",
            phoneNumber = UniquePhone(),
        });
        enrolled.EnsureSuccessStatusCode();
        var account = await enrolled.Content.ReadFromJsonAsync<JsonElement>();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.GetProperty("accessToken").GetString());
        request.Content = JsonContent.Create(new
        {
            name = $"Tenant {prefix} {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
        });
        var created = await client.SendAsync(request);
        created.EnsureSuccessStatusCode();
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();

        return (body.GetProperty("activeShopId").GetGuid(), body.GetProperty("accessToken").GetString()!);
    }

    internal static async Task<Guid> CreateItemAsync(HttpClient client, string token, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/items");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name,
            barcode = $"ITM-{Guid.NewGuid():N}",
            description = "Isolation fixture",
            uom = "kg",
            isActive = true,
            hsnCode = "10063090",
            defaultTaxRatePercent = 5m,
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreatePurchaseOrderAsync(HttpClient client, string token)
    {
        var firstItem = await CreateItemAsync(client, token, "PO Item A");
        var secondItem = await CreateItemAsync(client, token, "PO Item B");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/purchase-orders");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            notes = "Isolation fixture",
            supplierName = "Acme Traders",
            supplierReference = $"SUP-{Guid.NewGuid():N}",
            lines = new[]
            {
                new { itemId = firstItem, description = "Item A", expectedQuantity = 3, unitCost = 100m },
                new { itemId = secondItem, description = "Item B", expectedQuantity = 2, unitCost = 25m },
            },
        });
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("purchaseOrderId").GetGuid();
    }

    /// <summary>Opens a runtime-role connection scoped to one shop, as a request would be.</summary>
    private async Task<NpgsqlConnection> OpenScopedAsync(Guid shopId)
    {
        var connection = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            select set_config('app.current_user_id', @user_id, false);
            select set_config('app.active_shop_id', @shop_id, false);
            """;
        command.Parameters.AddWithValue("user_id", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("shop_id", shopId.ToString());
        await command.ExecuteNonQueryAsync();

        return connection;
    }

    private async Task<T> ReadAsOwnerAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (T)(await command.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task ForeignShop_SelectUpdateDeleteDenied()
    {
        using var client = CreateClient();
        var (victimShop, victimToken) = await CreateShopWithTokenAsync(client, "victim");
        var (attackerShop, _) = await CreateShopWithTokenAsync(client, "attacker");
        var victimItem = await CreateItemAsync(client, victimToken, "Victim Rice");

        await using var attacker = await OpenScopedAsync(attackerShop);

        await using var select = new NpgsqlCommand("select count(*) from items where id = @id", attacker);
        select.Parameters.AddWithValue("id", victimItem);
        Assert.Equal(0L, (long)(await select.ExecuteScalarAsync())!);

        await using var update = new NpgsqlCommand("update items set name = 'Seized' where id = @id", attacker);
        update.Parameters.AddWithValue("id", victimItem);
        Assert.Equal(0, await update.ExecuteNonQueryAsync());

        await using var delete = new NpgsqlCommand("delete from items where id = @id", attacker);
        delete.Parameters.AddWithValue("id", victimItem);
        Assert.Equal(0, await delete.ExecuteNonQueryAsync());

        // The row is untouched and still belongs to the shop that created it.
        Assert.Equal(
            "Victim Rice",
            await ReadAsOwnerAsync<string>("select name from items where id = @id", ("id", victimItem)));
        Assert.Equal(
            victimShop,
            await ReadAsOwnerAsync<Guid>("select shop_id from items where id = @id", ("id", victimItem)));
    }

    [Fact]
    public async Task ForeignShop_InsertRejected()
    {
        using var client = CreateClient();
        var (victimShop, _) = await CreateShopWithTokenAsync(client, "insert-victim");
        var (attackerShop, _) = await CreateShopWithTokenAsync(client, "insert-attacker");

        await using var attacker = await OpenScopedAsync(attackerShop);
        await using var insert = new NpgsqlCommand("insert into items (shop_id) values (@shop)", attacker);
        insert.Parameters.AddWithValue("shop", victimShop);

        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Equal(0L, await ReadAsOwnerAsync<long>("select count(*) from items where shop_id = @shop", ("shop", victimShop)));
    }

    [Fact]
    public async Task ForeignParent_InsertRejected()
    {
        using var client = CreateClient();
        var (_, victimToken) = await CreateShopWithTokenAsync(client, "parent-victim");
        var (attackerShop, _) = await CreateShopWithTokenAsync(client, "parent-attacker");
        var victimPurchaseOrder = await CreatePurchaseOrderAsync(client, victimToken);

        var linesBefore = await ReadAsOwnerAsync<long>(
            "select count(*) from purchase_order_lines where purchase_order_id = @po",
            ("po", victimPurchaseOrder));

        await using var attacker = await OpenScopedAsync(attackerShop);
        await using var insert = new NpgsqlCommand(
            "insert into purchase_order_lines (purchase_order_id) values (@po)",
            attacker);
        insert.Parameters.AddWithValue("po", victimPurchaseOrder);

        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Equal(
            linesBefore,
            await ReadAsOwnerAsync<long>(
                "select count(*) from purchase_order_lines where purchase_order_id = @po",
                ("po", victimPurchaseOrder)));
    }

    /// <summary>
    /// A handler that forgets its own <c>shop_id</c> filter is the realistic
    /// failure this boundary exists for, so the query here deliberately has no
    /// predicate at all and the database is left to supply one.
    /// </summary>
    [Fact]
    public async Task UnscopedRepositoryQuery_ReturnsOnlyActiveShop()
    {
        using var client = CreateClient();
        var (ownShop, ownToken) = await CreateShopWithTokenAsync(client, "unscoped-own");
        var (otherShop, otherToken) = await CreateShopWithTokenAsync(client, "unscoped-other");
        await CreateItemAsync(client, ownToken, "Mine");
        await CreateItemAsync(client, otherToken, "Theirs");

        Assert.True(
            await ReadAsOwnerAsync<long>("select count(*) from items where shop_id = @shop", ("shop", otherShop)) > 0,
            "The other shop must actually own rows, or this test proves nothing.");

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_factory.RuntimeConnectionString)
            .UseSnakeCaseNamingConvention()
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;

        await using var context = new ApplicationDbContext(options);
        await context.Database.OpenConnectionAsync();
        try
        {
            await context.Database.ExecuteSqlAsync(
                $"select set_config('app.active_shop_id', {ownShop.ToString()}, false)");

            // No Where clause: whatever comes back, the database chose it.
            var items = await context.Items.AsNoTracking().ToListAsync();

            Assert.NotEmpty(items);
            Assert.All(items, item => Assert.Equal(ownShop, item.ShopId));
            Assert.DoesNotContain(items, item => item.ShopId == otherShop);
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    [Fact]
    public async Task ShopTallySettings_ForeignShopAccessDenied()
    {
        using var client = CreateClient();
        var (victimShop, victimToken) = await CreateShopWithTokenAsync(client, "tally-victim");
        var (attackerShop, _) = await CreateShopWithTokenAsync(client, "tally-attacker");

        using var saveRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{victimShop}/tally-settings");
        saveRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", victimToken);
        saveRequest.Content = JsonContent.Create(new { companyName = "Victim Tally Co", expectedVersion = 0 });
        var saved = await client.SendAsync(saveRequest);
        saved.EnsureSuccessStatusCode();

        await using var attacker = await OpenScopedAsync(attackerShop);

        await using var select = new NpgsqlCommand(
            "select count(*) from shop_tally_settings where shop_id = @shop",
            attacker);
        select.Parameters.AddWithValue("shop", victimShop);
        Assert.Equal(0L, (long)(await select.ExecuteScalarAsync())!);

        await using var update = new NpgsqlCommand(
            "update shop_tally_settings set company_name = 'Seized' where shop_id = @shop",
            attacker);
        update.Parameters.AddWithValue("shop", victimShop);
        Assert.Equal(0, await update.ExecuteNonQueryAsync());

        await using var delete = new NpgsqlCommand(
            "delete from shop_tally_settings where shop_id = @shop",
            attacker);
        delete.Parameters.AddWithValue("shop", victimShop);
        Assert.Equal(0, await delete.ExecuteNonQueryAsync());

        await using var insert = new NpgsqlCommand(
            "insert into shop_tally_settings (shop_id, version, company_name) values (@shop, 0, 'Injected')",
            attacker);
        insert.Parameters.AddWithValue("shop", victimShop);
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);

        Assert.Equal(
            "Victim Tally Co",
            await ReadAsOwnerAsync<string>(
                "select company_name from shop_tally_settings where shop_id = @shop",
                ("shop", victimShop)));
    }

    [Fact]
    public async Task ShopGstFilingProfileRevisions_ForeignShopAccessDenied()
    {
        using var client = CreateClient();
        var (victimShop, victimToken) = await CreateShopWithTokenAsync(client, "gst-victim");
        var (attackerShop, _) = await CreateShopWithTokenAsync(client, "gst-attacker");

        using var taxProfileRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{victimShop}/tax-profile");
        taxProfileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", victimToken);
        taxProfileRequest.Content = JsonContent.Create(new
        {
            legalName = "Victim Shop Pvt Ltd",
            stateCode = "29",
            taxRegime = "Regular",
            gstNumber = "29AAPFU0939F1ZR",
            invoiceSeriesCode = "A",
            eInvoiceStatus = "BelowThreshold",
        });
        var taxSaved = await client.SendAsync(taxProfileRequest);
        taxSaved.EnsureSuccessStatusCode();

        var firstOfMonth = new DateOnly(BusinessDates.Today.Year, BusinessDates.Today.Month, 1);
        using var declareRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{victimShop}/gst-filing-profile");
        declareRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", victimToken);
        declareRequest.Content = JsonContent.Create(new
        {
            effectiveFrom = firstOfMonth,
            filingFrequency = "Monthly",
            turnoverBand = "UpToFiveCrore",
            registrationDate = (string?)null,
            expectedRevision = 0,
            reason = "Victim initial profile",
        });
        var declared = await client.SendAsync(declareRequest);
        declared.EnsureSuccessStatusCode();

        await using var attacker = await OpenScopedAsync(attackerShop);

        await using var select = new NpgsqlCommand(
            "select count(*) from shop_gst_filing_profile_revisions where shop_id = @shop",
            attacker);
        select.Parameters.AddWithValue("shop", victimShop);
        Assert.Equal(0L, (long)(await select.ExecuteScalarAsync())!);

        await using var insert = new NpgsqlCommand(
            """
            insert into shop_gst_filing_profile_revisions
                (id, shop_id, revision, effective_from, filing_frequency, turnover_band, declared_by_user_id, declared_at, reason, created_at)
            values (@id, @shop, 2, @eff, 1, 1, @user, now(), 'Injected', now())
            """,
            attacker);
        insert.Parameters.AddWithValue("id", Guid.NewGuid());
        insert.Parameters.AddWithValue("shop", victimShop);
        insert.Parameters.AddWithValue("eff", firstOfMonth);
        insert.Parameters.AddWithValue("user", Guid.NewGuid());
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);

        Assert.Equal(
            1L,
            await ReadAsOwnerAsync<long>(
                "select count(*) from shop_gst_filing_profile_revisions where shop_id = @shop",
                ("shop", victimShop)));
    }

    [Fact]
    public async Task GstOutwardLines_ForeignShopAccessDenied()
    {
        using var client = CreateClient();
        var (victimShop, victimToken) = await CreateShopWithTokenAsync(client, "ledger-victim");
        var (attackerShop, _) = await CreateShopWithTokenAsync(client, "ledger-attacker");

        using var taxProfileRequest = new HttpRequestMessage(HttpMethod.Put, $"/api/shops/{victimShop}/tax-profile");
        taxProfileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", victimToken);
        taxProfileRequest.Content = JsonContent.Create(new
        {
            legalName = "Victim Ledger Shop Pvt Ltd",
            stateCode = "29",
            taxRegime = "Regular",
            gstNumber = "29AAPFU0939F1ZR",
            invoiceSeriesCode = "A",
            eInvoiceStatus = "BelowThreshold",
        });
        (await client.SendAsync(taxProfileRequest)).EnsureSuccessStatusCode();

        var barcode = $"ITM-{Guid.NewGuid():N}";
        using var inboundReq = new HttpRequestMessage(HttpMethod.Post, "/api/inventory/inbound");
        inboundReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", victimToken);
        inboundReq.Content = JsonContent.Create(new
        {
            barcode,
            itemName = "Ledger Item",
            batchNumber = "B-RLS-1",
            quantity = 5m,
            costPrice = 80m,
            salesPrice = 100m,
            mrp = 120m,
            taxRatePercent = 18m,
            isPriceIncludingTax = false,
            hsnCode = "8471",
            uom = "pcs",
        });
        var inboundResp = await client.SendAsync(inboundReq);
        inboundResp.EnsureSuccessStatusCode();
        var batchId = (await inboundResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("inventoryBatchId").GetGuid();

        using var saleReq = new HttpRequestMessage(HttpMethod.Post, "/api/sales");
        saleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", victimToken);
        saleReq.Content = JsonContent.Create(new
        {
            idempotencyKey = Guid.NewGuid().ToString("N"),
            paymentMethod = 0,
            paidAmount = 118m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = "B-RLS-1",
                    itemName = "Ledger Item",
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
        (await client.SendAsync(saleReq)).EnsureSuccessStatusCode();

        await using var attacker = await OpenScopedAsync(attackerShop);
        await using var select = new NpgsqlCommand(
            "select count(*) from gst_outward_lines where shop_id = @shop",
            attacker);
        select.Parameters.AddWithValue("shop", victimShop);
        Assert.Equal(0L, (long)(await select.ExecuteScalarAsync())!);

        await using var insert = new NpgsqlCommand(
            """
            insert into gst_outward_lines
                (id, shop_id, gstin, seller_tax_regime, doc_kind, entry_kind, doc_type, doc_series, doc_number,
                 doc_date, return_period, fiscal_year_start, sale_id, buyer_reg_type, place_of_supply,
                 is_interstate, reverse_charge, line_number, supply_class, needs_class_review, uqc, quantity,
                 rate_percent, taxable_value, igst, cgst, sgst_utgst, cess, is_union_territory_tax,
                 invoice_value, snapshot_version, created_at)
            values
                (@id, @shop, '29AAPFU0939F1ZR', 1, 1, 1, 1, 'A', 'A/2627/000999',
                 date '2026-11-04', 202611, 2026, @sale, 0, '29',
                 false, false, 1, 1, false, 'NOS', 1,
                 18, 100, 0, 9, 9, 0, false,
                 118, 3, now())
            """,
            attacker);
        insert.Parameters.AddWithValue("id", Guid.NewGuid());
        insert.Parameters.AddWithValue("shop", victimShop);
        insert.Parameters.AddWithValue("sale", Guid.NewGuid());
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);

        await using var ownerConn = new NpgsqlConnection(_factory.MigratorConnectionString);
        await ownerConn.OpenAsync();
        await using var tx = await ownerConn.BeginTransactionAsync();
        await using (var setScope = new NpgsqlCommand("select set_config('app.active_shop_id', @shop, true)", ownerConn, tx))
        {
            setScope.Parameters.AddWithValue("shop", victimShop.ToString());
            await setScope.ExecuteNonQueryAsync();
        }
        await using var count = new NpgsqlCommand("select count(*) from gst_outward_lines where shop_id = @shop", ownerConn, tx);
        count.Parameters.AddWithValue("shop", victimShop);
        Assert.Equal(1L, (long)(await count.ExecuteScalarAsync())!);
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task ForeignShop_GstReturnPeriodsAndEvents_SelectAndInsertDenied()
    {
        using var client = CreateClient();
        var (victimShop, _) = await CreateShopWithTokenAsync(client, "gst-ret-victim");
        var (attackerShop, _) = await CreateShopWithTokenAsync(client, "gst-ret-attacker");

        var periodId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        await using (var seedConn = new NpgsqlConnection(_factory.MigratorConnectionString))
        {
            await seedConn.OpenAsync();
            await using var seedPeriod = new NpgsqlCommand(
                """
                insert into gst_return_periods
                    (id, shop_id, gstin, return_type, period_kind, period_start, period_end, status,
                     prepared_at, prepared_by_user_id, prepared_hash, created_at)
                values
                    (@id, @shop, '29AAPFU0939F1ZR', 1, 1, date '2026-10-01', date '2026-10-31', 2,
                     now(), @actor, repeat('a', 64), now())
                """,
                seedConn);
            seedPeriod.Parameters.AddWithValue("id", periodId);
            seedPeriod.Parameters.AddWithValue("shop", victimShop);
            seedPeriod.Parameters.AddWithValue("actor", Guid.NewGuid());
            await seedPeriod.ExecuteNonQueryAsync();

            await using var seedEvent = new NpgsqlCommand(
                """
                insert into gst_return_period_events
                    (id, shop_id, gst_return_period_id, action, hash, actor_user_id, occurred_at, created_at)
                values
                    (@id, @shop, @period, 1, repeat('a', 64), @actor, now(), now())
                """,
                seedConn);
            seedEvent.Parameters.AddWithValue("id", eventId);
            seedEvent.Parameters.AddWithValue("shop", victimShop);
            seedEvent.Parameters.AddWithValue("period", periodId);
            seedEvent.Parameters.AddWithValue("actor", Guid.NewGuid());
            await seedEvent.ExecuteNonQueryAsync();
        }

        await using var attacker = await OpenScopedAsync(attackerShop);
        await using (var selectPeriods = new NpgsqlCommand(
            "select count(*) from gst_return_periods where shop_id = @shop",
            attacker))
        {
            selectPeriods.Parameters.AddWithValue("shop", victimShop);
            Assert.Equal(0L, (long)(await selectPeriods.ExecuteScalarAsync())!);
        }

        await using (var selectEvents = new NpgsqlCommand(
            "select count(*) from gst_return_period_events where shop_id = @shop",
            attacker))
        {
            selectEvents.Parameters.AddWithValue("shop", victimShop);
            Assert.Equal(0L, (long)(await selectEvents.ExecuteScalarAsync())!);
        }

        await using (var insertPeriod = new NpgsqlCommand(
            """
            insert into gst_return_periods
                (id, shop_id, gstin, return_type, period_kind, period_start, period_end, status, created_at)
            values
                (@id, @shop, '29AAPFU0939F1ZR', 1, 1, date '2026-11-01', date '2026-11-30', 1, now())
            """,
            attacker))
        {
            insertPeriod.Parameters.AddWithValue("id", Guid.NewGuid());
            insertPeriod.Parameters.AddWithValue("shop", victimShop);
            var ex = await Assert.ThrowsAsync<PostgresException>(() => insertPeriod.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
        }

        await using (var insertEvent = new NpgsqlCommand(
            """
            insert into gst_return_period_events
                (id, shop_id, gst_return_period_id, action, hash, actor_user_id, occurred_at, created_at)
            values
                (@id, @shop, @period, 1, repeat('b', 64), @actor, now(), now())
            """,
            attacker))
        {
            insertEvent.Parameters.AddWithValue("id", Guid.NewGuid());
            insertEvent.Parameters.AddWithValue("shop", victimShop);
            insertEvent.Parameters.AddWithValue("period", periodId);
            insertEvent.Parameters.AddWithValue("actor", Guid.NewGuid());
            var ex = await Assert.ThrowsAsync<PostgresException>(() => insertEvent.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
        }
    }
}
