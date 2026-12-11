using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Which business day a posting belongs to: an Indian shop's day starts at 18:30 UTC, the sales
/// list, dashboard, P&amp;L and every export read the stored business date, and a later change of the
/// shop's time zone leaves posted dates alone.
/// </summary>
public abstract class BusinessPostingPeriodTestBase(
    PostgreSqlTestFixture fixture,
    Action<IServiceCollection>? extraServices = null) : IAsyncLifetime, IDisposable
{
    private protected readonly ApiWebApplicationFactory _factory = new(fixture, services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<SettableClock>();
        services.AddSingleton<TimeProvider>(sp => sp.GetRequiredService<SettableClock>());
        extraServices?.Invoke(services);
    }, productionLockBudgets: true);

    private protected SettableClock Clock => _factory.Services.GetRequiredService<SettableClock>();

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected static object SaleBody(Stock stock) => new
    {
        idempotencyKey = $"sale-{Guid.NewGuid():N}",
        customerName = "Walk-in Customer",
        customerPhone = "+919876543210",
        paymentMethod = (int)PaymentMethod.Cash,
        paidAmount = 118m,
        dueAmount = 0m,
        items = new[]
        {
            new
            {
                barcode = stock.Barcode,
                batchNumber = "B-001",
                itemName = stock.ItemName,
                quantity = 1m,
                costPrice = 80m,
                salesPrice = 100m,
                mrp = 120m,
                taxRatePercent = 18m,
                isPriceIncludingTax = false,
                inventoryBatchId = stock.BatchId,
            },
        },
    };

    private protected static object OfflinePayload(
        string clientSaleId,
        string invoiceNumber,
        Stock stock,
        DateTimeOffset soldAt,
        Guid issuer) => new
        {
            clientSaleId,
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
            issuedByUserId = issuer,
            items = new[]
        {
            new
            {
                barcode = stock.Barcode,
                batchNumber = "B-001",
                itemName = stock.ItemName,
                quantity = 1m,
                costPrice = 80m,
                salesPrice = 100m,
                mrp = 120m,
                taxRatePercent = 18m,
                isPriceIncludingTax = false,
                inventoryBatchId = stock.BatchId,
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
        };

    private protected async Task<JsonElement> OfflineSyncAsync(Shop shop, object sale)
    {
        await LegacyOfflineExpiryHistory.SeedAsync(_factory, shop.Token);
        using var response = await SendAsync(
            shop,
            HttpMethod.Post,
            "/api/sales/offline-sync",
            new { deviceId = "till-1", sales = new[] { sale } });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return JsonElement.Parse(content).GetProperty("results")[0].Clone();
    }

    private protected static Task<HttpResponseMessage> ResolveRetryAsync(Shop shop, Guid caseId, uint version, string operationId) =>
        SendAsync(shop, HttpMethod.Post, $"/api/offline-reconciliation/{caseId}/resolve", new
        {
            operationId,
            expectedVersion = version,
            action = "RetryHistoricalLease",
            reason = "Owner reopened the month for this invoice",
        });

    private protected static DateOnly ClosedMonth() =>
        new DateOnly(BusinessDates.Today.Year, BusinessDates.Today.Month, 1).AddMonths(-2);

    private protected static string MonthKey(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private protected static object Transition(string reason, string operationKey) => new { reason, operationKey };

    private protected static async Task<Shop> SwitchTokenAsync(Shop shop)
    {
        using var login = await shop.Client.PostAsJsonAsync("/api/auth/login", new { identifier = shop.Email, password = "Pass123!Aa" });
        var loginBody = await login.Content.ReadAsStringAsync();
        Assert.True(login.StatusCode == HttpStatusCode.OK, loginBody);
        var signedIn = shop with { Token = JsonElement.Parse(loginBody).GetProperty("accessToken").GetString()! };

        using var response = await SendAsync(signedIn, HttpMethod.Post, "/api/shops/switch", new { shopId = shop.ShopId });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {content}");
        return shop with { Token = JsonElement.Parse(content).GetProperty("accessToken").GetString()! };
    }

    private protected async Task SetRoleAsync(Shop shop, string role)
    {
        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "UPDATE shop_memberships SET role = @role WHERE shop_id = @shop AND user_id = @user", connection);
        command.Parameters.AddWithValue("role", role);
        command.Parameters.AddWithValue("shop", shop.ShopId);
        command.Parameters.AddWithValue("user", shop.UserId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    /// <summary>Reads as the database owner, so row security does not hide what the test asserts on.</summary>
    private protected async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var scalar = (await command.ExecuteScalarAsync())!;
        return scalar is DateTime instant && typeof(T) == typeof(DateTimeOffset)
            ? (T)(object)new DateTimeOffset(DateTime.SpecifyKind(instant, DateTimeKind.Utc))
            : (T)scalar;
    }

    private protected Task<long> PeriodRowsAsync(Shop shop) =>
        ScalarAsync<long>("SELECT count(*) FROM posting_periods WHERE shop_id = @shop", ("shop", shop.ShopId));

    private protected Task<long> LedgerRowsAsync(Shop shop, Guid customerId) =>
        ScalarAsync<long>(
            "SELECT count(*) FROM customer_ledger_entries WHERE shop_id = @shop AND customer_id = @customer",
            ("shop", shop.ShopId), ("customer", customerId));

    private protected enum Waiter
    {
        /// <summary>A close or reopen: queued on the row's FOR UPDATE, or on the first-touch insert.</summary>
        Close,

        /// <summary>A posting fence: queued on the row's FOR SHARE, or on the first-touch insert.</summary>
        Posting,
    }

    /// <summary>
    /// Waits until a session is parked on a lock in the specific statement the given waiter runs, so an
    /// unrelated waiter (another fence caller, a sale) can never satisfy it.
    /// </summary>
    private protected async Task WaitUntilBlockedOnPeriodAsync(Waiter waiter)
    {
        var lockStatement = waiter == Waiter.Close ? "%FROM posting_periods%FOR UPDATE%" : "%FROM posting_periods%FOR SHARE%";
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            var waiting = await ScalarAsync<long>(
                """
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = current_database() AND pid <> pg_backend_pid()
                  AND wait_event_type = 'Lock'
                  AND (query ILIKE @lockStatement OR query ILIKE '%INSERT INTO posting_periods%')
                """,
                ("lockStatement", lockStatement));
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"No {waiter} session ever waited on a posting period lock.");
    }

    /// <summary>
    /// One independent posting-style transaction: its own scope, context and connection, with the
    /// shop's row security context set the way the tenant write scope does.
    /// </summary>
    private protected sealed class PostingTx : IAsyncDisposable
    {
        private readonly AsyncServiceScope _scope;
        private readonly ApplicationDbContext _db;
        private readonly IDbContextTransaction _transaction;
        private bool _finished;

        private PostingTx(AsyncServiceScope scope, ApplicationDbContext db, IDbContextTransaction transaction)
        {
            _scope = scope;
            _db = db;
            _transaction = transaction;
        }

        public static async Task<PostingTx> BeginAsync(IServiceProvider services, Guid shopId)
        {
            var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var transaction = await db.Database.BeginTransactionAsync();
            await scope.ServiceProvider.GetRequiredService<ITenantWriteScope>().EnterAsync(shopId);
            return new PostingTx(scope, db, transaction);
        }

        public Task<ErrorOr<PostingPeriodLease>> AuthorizeAsync(Guid shopId, DateOnly businessDate) =>
            _scope.ServiceProvider.GetRequiredService<IPostingPeriodPolicy>().AuthorizeForWriteAsync(shopId, businessDate);

        public async Task<string> LockTimeoutAsync() =>
            (await _db.Database.SqlQuery<string>($"SELECT current_setting('lock_timeout') AS \"Value\"").ToListAsync()).Single();

        public async Task SetLockTimeoutAsync(string value) =>
            await _db.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', {value}, true)");

        public async Task LockForTransitionAsync(Guid shopId, DateOnly month)
        {
            var (start, _) = PostingPeriod.MonthOf(month);
            var locked = await _scope.ServiceProvider.GetRequiredService<IPostingPeriodRepository>().LockForTransitionAsync(shopId, start);
            Assert.NotEqual(RowLockOutcome.TimedOut, locked.Outcome);
        }

        public async Task AddLedgerAsync(Shop shop, Guid customerId, DateOnly date)
        {
            var entry = CustomerLedgerEntry.Create(
                shop.ShopId, customerId, saleId: null, CustomerLedgerEntryType.PaymentReceived, 10m, date, "stand-in posting", shop.UserId);
            Assert.False(entry.IsError);
            _db.CustomerLedgerEntries.Add(entry.Value);
            await _db.SaveChangesAsync();
        }

        /// <summary>A close that has done everything but commit: it holds the period row FOR UPDATE.</summary>
        public async Task CloseAsync(Shop shop, DateOnly month)
        {
            var periods = _scope.ServiceProvider.GetRequiredService<IPostingPeriodRepository>();
            var (start, end) = PostingPeriod.MonthOf(month);
            await periods.EnsureExistsAsync(shop.ShopId, start, end);
            var locked = await periods.LockForTransitionAsync(shop.ShopId, start);
            var period = locked.Period;
            Assert.NotNull(period);
            var closed = period.Close(shop.UserId, DateTimeOffset.UtcNow, BusinessDates.Today, "held close");
            Assert.False(closed.IsError);
            await periods.AddEventAsync(closed.Value);
            await _db.SaveChangesAsync();
        }

        public async Task CommitAsync()
        {
            await _transaction.CommitAsync();
            _finished = true;
        }

        public async Task RollbackAsync()
        {
            await _transaction.RollbackAsync();
            _finished = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_finished)
            {
                await _transaction.RollbackAsync();
            }

            await _transaction.DisposeAsync();
            await _scope.DisposeAsync();
        }
    }

    // ── Setup ───────────────────────────────────────────────────────────────────

    private protected static readonly DateOnly Oct20 = new(2026, 10, 20);

    private protected static readonly DateOnly Oct21 = new(2026, 10, 21);

    private protected static readonly DateOnly June1 = new(2026, 6, 1);

    private protected static readonly DateOnly June30 = new(2026, 6, 30);

    private protected static readonly DateOnly July1 = new(2026, 7, 1);

    private protected static readonly DateOnly July2 = new(2026, 7, 2);

    private protected static readonly DateOnly July31 = new(2026, 7, 31);

    private protected static readonly DateOnly Aug1 = new(2026, 8, 1);

    private protected static readonly DateOnly Aug31 = new(2026, 8, 31);

    private protected static DateTimeOffset Utc(int year, int month, int day, int hour, int minute, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    private protected sealed class SettableClock : TimeProvider
    {
        private DateTimeOffset? _at;

        public void Set(DateTimeOffset at) => _at = at;

        public override DateTimeOffset GetUtcNow() => _at ?? System.GetUtcNow();
    }

    private protected sealed record Shop(HttpClient Client, string Token, Guid ShopId, Guid UserId, string Email) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }

    private protected sealed record Stock(string Barcode, string ItemName, Guid BatchId);

    private protected sealed record SaleRow(string InvoiceNumber);

    private protected sealed record AdjustmentRow(string Entry, string Invoice);

    private protected sealed record TallyVoucher(string Number, string Type, string Date);

    // Sign-in runs on the real clock; the clock only moves once the token exists.
    private protected async Task<Shop> OpenShopAsync(string? gstin = null, string? invoiceSeriesCode = null)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var email = $"business-period-{Guid.NewGuid():N}@test.com";
        var enrolled = await client.EnrollAsync(new
        {
            email,
            password = "Pass123!Aa",
            firstName = "Period",
            lastName = "Owner",
        });
        enrolled.EnsureSuccessStatusCode();
        var enrolledBody = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        var token = enrolledBody.GetProperty("accessToken").GetString()!;

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/shops");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new
        {
            name = $"Shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = gstin ?? TestTaxProfile.NewGstin(),
            taxProfile = invoiceSeriesCode is null
                ? TestTaxProfile.Regular
                : new { stateCode = "29", taxRegime = "Regular", eInvoiceStatus = "BelowThreshold", invoiceSeriesCode },
        });
        using var created = await client.SendAsync(request);
        created.EnsureSuccessStatusCode();
        var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
        var shopToken = createdBody.GetProperty("accessToken").GetString()!;
        var claims = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(shopToken).Claims.ToList();
        var shopId = Guid.Parse(claims.Single(c => c.Type == "active_shop_id").Value);
        var userId = Guid.Parse(claims.Single(c => c.Type is "sub" or "nameid" or System.Security.Claims.ClaimTypes.NameIdentifier).Value);
        return new Shop(client, shopToken, shopId, userId, email);
    }

    private protected static async Task<HttpResponseMessage> SendAsync(Shop shop, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", shop.Token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await shop.Client.SendAsync(request);
    }

    private protected static async Task<JsonDocument> GetJsonAsync(Shop shop, string path)
    {
        using var response = await SendAsync(shop, HttpMethod.Get, path);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return JsonDocument.Parse(content);
    }

    private protected static async Task<Guid> AddCustomerAsync(Shop shop)
    {
        using var customer = await SendAsync(shop, HttpMethod.Post, "/api/customers", new
        {
            name = "Due Customer",
            phoneNumber = "+919812345678",
            address = (string?)null,
            isActive = true,
            creditLimit = 1_000_000m,
            creditPolicyMode = "Enforced",
        });
        customer.EnsureSuccessStatusCode();
        return (await customer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("customerId").GetGuid();
    }

    /// <summary>Plenty of one item at 100 + 18% GST, so a sale is Rs 118.</summary>
    private protected static async Task<Stock> StockAsync(Shop shop)
    {
        var barcode = $"BP-{Guid.NewGuid():N}";
        var itemName = $"Period Item {barcode[3..11]}";
        using var stock = await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName,
            barcode,
            itemDescription = (string?)null,
            hsnCode = "1006",
            uom = "pcs",
            batchNumber = "B-001",
            quantity = 100m,
            totalPurchaseCost = 8000m,
            mrp = 120m,
            salesPrice = 100m,
            taxRatePercent = 18m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
            expiryDate = (DateOnly?)null,
            manufacturingDate = (DateOnly?)null,
            supplierId = (Guid?)null,
            referenceNumber = (string?)null,
            notes = (string?)null,
            performedAt = (DateTimeOffset?)null,
        });
        var content = await stock.Content.ReadAsStringAsync();
        Assert.True(stock.IsSuccessStatusCode, content);
        var batchId = JsonSerializer.Deserialize<JsonElement>(content).GetProperty("inventoryBatchId").GetGuid();
        return new Stock(barcode, itemName, batchId);
    }

    /// <summary>One Rs 118 sale at the current clock; answers its invoice number.</summary>
    private protected async Task<string> SellAsync(Shop shop, Stock stock, Guid? customerId = null, decimal paid = 118m)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, "/api/sales", new
        {
            idempotencyKey = $"sale-{Guid.NewGuid():N}",
            customerId,
            customerName = customerId.HasValue ? "Due Customer" : "Walk-in Customer",
            customerPhone = customerId.HasValue ? "+919812345678" : "+919876543210",
            paymentMethod = paid < 118m ? (int)PaymentMethod.Credit : (int)PaymentMethod.Cash,
            paidAmount = paid,
            dueAmount = 118m - paid,
            items = new[]
            {
                new
                {
                    barcode = stock.Barcode,
                    batchNumber = "B-001",
                    itemName = stock.ItemName,
                    quantity = 1m,
                    costPrice = 80m,
                    salesPrice = 100m,
                    mrp = 120m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = false,
                    inventoryBatchId = stock.BatchId,
                },
            },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, content);
        var saleId = JsonSerializer.Deserialize<JsonElement>(content).GetProperty("saleId").GetGuid();
        return await QueryAsync(db => db.Sales.AsNoTracking().Where(s => s.Id == saleId).Select(s => s.InvoiceNumber).SingleAsync());
    }

    private protected async Task<Guid> ReturnAsync(Shop shop, string invoiceNumber)
    {
        var (saleId, lineId) = await QueryAsync(async db =>
        {
            var sale = await db.Sales.AsNoTracking().Include(s => s.Items).SingleAsync(s => s.InvoiceNumber == invoiceNumber);
            return (sale.Id, sale.Items.Single().Id);
        });
        using var response = await SendAsync(shop, HttpMethod.Post, $"/api/sales/{saleId}/returns", new
        {
            payoutDestination = (int)ReturnPayoutDestination.Refund,
            dueReductionOverrideAmount = (decimal?)null,
            dueOverrideReason = (string?)null,
            notes = (string?)null,
            creditNoteReason = (string?)null,
            items = new[]
            {
                new
                {
                    saleItemId = lineId,
                    quantity = 1m,
                    lineType = (int)SaleLineType.Goods,
                    condition = (int)SaleReturnCondition.Restockable,
                    approvedRefundAmount = (decimal?)null,
                    notes = (string?)null,
                },
            },
        });
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return await QueryAsync(db => db.SaleReturns.AsNoTracking().Where(r => r.SaleId == saleId).Select(r => r.Id).SingleAsync());
    }

    // ── Reads ───────────────────────────────────────────────────────────────────

    private protected static async Task<IReadOnlyList<SaleRow>> SalesListAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var body = await GetJsonAsync(shop, $"/api/sales?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&pageSize=100");
        return body.RootElement.GetProperty("items").EnumerateArray()
            .Select(i => new SaleRow(i.GetProperty("invoiceNumber").GetString()!))
            .ToList();
    }

    private protected static Task<HttpResponseMessage> ExportAsync(Shop shop, string format, DateOnly from, DateOnly to) =>
        SendAsync(
            shop,
            HttpMethod.Get,
            $"/api/exports/sales?format={format}&level=summary&startDate={from:yyyy-MM-dd}&endDate={to:yyyy-MM-dd}");

    private protected static async Task<IReadOnlyList<TallyVoucher>> TallyVouchersAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await SendAsync(shop, HttpMethod.Get,
            $"/api/exports/tally?scope=All&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, Encoding.UTF8.GetString(bytes));
        return TallyImportXml.ReadVouchers(bytes).Descendants("VOUCHER")
            .Select(v => new TallyVoucher((string)v.Element("VOUCHERNUMBER")!, (string)v.Attribute("VCHTYPE")!, (string)v.Element("DATE")!))
            .ToList();
    }

    private protected static async Task<XLWorkbook> WorkbookAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await ExportAsync(shop, "xlsx", from, to);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
    }

    private protected static async Task<IReadOnlyList<string>> XlsxSaleNumbersAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var workbook = await WorkbookAsync(shop, from, to);
        var sheet = workbook.Worksheets.First(w => w.Name != "Return Adjustments");
        var header = sheet.RowsUsed().First(r => r.CellsUsed().Any(c => c.GetString() == "Invoice #"));
        var column = header.CellsUsed().First(c => c.GetString() == "Invoice #").Address.ColumnNumber;
        var numbers = new List<string>();
        for (var row = header.RowNumber() + 1; !sheet.Cell(row, column).IsEmpty(); row++)
        {
            numbers.Add(sheet.Cell(row, column).GetString());
        }

        return numbers.Where(n => n != "Returns on earlier sales").ToList();
    }

    private protected static async Task<IReadOnlyList<AdjustmentRow>> XlsxAdjustmentRowsAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var workbook = await WorkbookAsync(shop, from, to);
        var sheet = workbook.Worksheet("Return Adjustments");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Posting Date").RowNumber();
        var rows = new List<AdjustmentRow>();
        for (var row = header + 1; !sheet.Cell(row, 3).IsEmpty(); row++)
        {
            rows.Add(new AdjustmentRow(sheet.Cell(row, 2).GetString(), sheet.Cell(row, 4).GetString()));
        }

        return rows;
    }

    private protected Task<Guid> SaleIdAsync(string invoice) =>
        QueryAsync(db => db.Sales.AsNoTracking().Where(x => x.InvoiceNumber == invoice).Select(x => x.Id).SingleAsync());

    private protected Task<Guid> SaleLineIdAsync(string invoice) =>
        QueryAsync(
            db => db.Sales.AsNoTracking().Where(x => x.InvoiceNumber == invoice).SelectMany(x => x.Items).Select(i => i.Id).SingleAsync());

    private protected static async Task<string> ProfitLossBodyAsync(Shop shop, DateOnly from, DateOnly to)
    {
        using var response = await SendAsync(
            shop,
            HttpMethod.Get,
            $"/api/sales/profit-loss?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&pageSize=100");
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, content);
        return content;
    }

    /// <summary>Every cell of the June sales export, as text; equal before and after means the same totals.</summary>
    private protected static async Task<IReadOnlyList<string>> JuneSalesDatasetAsync(Shop shop)
    {
        using var workbook = await WorkbookAsync(shop, June1, June30);
        return workbook.Worksheets
            .SelectMany(w => w.CellsUsed()
                .Where(c => w.Cell(c.Address.RowNumber, 1).GetString() != "Generated:") // the export stamps when it ran
                .Select(c => $"{w.Name}!{c.Address}={c.GetString()}"))
            .ToList();
    }

    private protected async Task<T> QueryAsync<T>(Func<ApplicationDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }
}
