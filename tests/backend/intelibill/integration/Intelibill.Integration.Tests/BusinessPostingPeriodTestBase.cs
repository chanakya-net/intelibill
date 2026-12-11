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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
/// <summary>
/// Which business day a posting belongs to: an Indian shop's day starts at 18:30 UTC, the sales
/// list, dashboard, P&amp;L and every export read the stored business date, and a later change of the
/// shop's time zone leaves posted dates alone.
/// </summary>
public abstract partial class BusinessPostingPeriodTestBase(
#pragma warning restore CA1506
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
}
