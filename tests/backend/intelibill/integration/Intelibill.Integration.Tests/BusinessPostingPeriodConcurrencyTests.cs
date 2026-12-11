using System.Net;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Posting;
using Intelibill.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class BusinessPostingPeriodConcurrencyTests(PostgreSqlTestFixture fixture) : BusinessPostingPeriodTestBase(fixture)
{
    [Fact]
    public async Task Fence_RequiresAnOpenTransaction()
    {
        using var shop = await OpenShopAsync();
        await using var scope = _factory.Services.CreateAsyncScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider
            .GetRequiredService<IPostingPeriodPolicy>()
            .AuthorizeForWriteAsync(shop.ShopId, new DateOnly(2026, 6, 15)));
    }

    [Fact]
    public async Task MissingPeriod_CannotBypassAuthorization()
    {
        using var shop = await OpenShopAsync();
        var month = ClosedMonth();
        Assert.Equal(0, await PeriodRowsAsync(shop));

        await using var posting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId);
        var lease = await posting.AuthorizeAsync(shop.ShopId, month.AddDays(14));
        Assert.False(lease.IsError);
        Assert.Equal(month, lease.Value.StartDate);

        // Nothing existed before the fence; it created the row and holds it.
        var closing = Task.Run(
            () => SendAsync(
                shop,
                HttpMethod.Post,
                $"/api/posting-periods/{MonthKey(month)}/close",
                Transition("books final", "missing-row")));
        await WaitUntilBlockedOnPeriodAsync(Waiter.Close);
        Assert.False(closing.IsCompleted);

        await posting.CommitAsync();
        using var response = await closing.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(1, await PeriodRowsAsync(shop));
        Assert.Equal(2, await ScalarAsync<int>(
            "SELECT state FROM posting_periods WHERE shop_id = @shop", ("shop", shop.ShopId)));
    }

    [Fact]
    public async Task PostRacesPeriodClose_CommittedBeforeCloseOrRejected()
    {
        // The fence is not wired into the sale workflow yet, so the posting side is a direct
        // transaction that takes the fence and commits a customer ledger entry on the business date.
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var month = ClosedMonth();
        var postingDate = month.AddDays(14);

        // Schedule A: the posting holds the fence, the close queues behind it, the posting commits first.
        await using (var posting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            Assert.False((await posting.AuthorizeAsync(shop.ShopId, postingDate)).IsError);
            var closing = Task.Run(
                () => SendAsync(
                    shop,
                    HttpMethod.Post,
                    $"/api/posting-periods/{MonthKey(month)}/close",
                    Transition("books final", "race-a")));
            await WaitUntilBlockedOnPeriodAsync(Waiter.Close);
            Assert.False(closing.IsCompleted);

            await posting.AddLedgerAsync(shop, customerId, postingDate);
            await posting.CommitAsync();
            using var response = await closing.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await VerifyCommittedPostingAsync(shop, customerId, month, postingDate);

        var receiptsBefore = await ScalarAsync<long>(
            "SELECT count(*) FROM operation_receipts WHERE shop_id = @shop",
            ("shop", shop.ShopId));

        await using var closeTx = await PostingTx.BeginAsync(_factory.Services, shop.ShopId);
        await closeTx.CloseAsync(shop, month);

        var refusedPosting = Task.Run(async () =>
        {
            await using var posting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId);
            var lease = await posting.AuthorizeAsync(shop.ShopId, postingDate);
            if (lease.IsError)
            {
                await posting.RollbackAsync();
                return lease;
            }

            await posting.AddLedgerAsync(shop, customerId, postingDate);
            await posting.CommitAsync();
            return lease;
        });
        await WaitUntilBlockedOnPeriodAsync(Waiter.Posting);
        Assert.False(refusedPosting.IsCompleted);

        await closeTx.CommitAsync();
        var refused = await refusedPosting.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(refused.IsError);
        Assert.Equal(ErrorType.Conflict, refused.FirstError.Type);
        Assert.Equal("PostingPeriod.Closed", refused.FirstError.Code);

        Assert.Equal(1, await LedgerRowsAsync(shop, customerId));
        Assert.Equal(
            receiptsBefore,
            await ScalarAsync<long>("SELECT count(*) FROM operation_receipts WHERE shop_id = @shop", ("shop", shop.ShopId)));
        Assert.Equal(3, await ScalarAsync<long>(
            "SELECT count(*) FROM posting_period_events WHERE shop_id = @shop", ("shop", shop.ShopId)));
    }

    private async Task VerifyCommittedPostingAsync(
        Shop shop,
        Guid customerId,
        DateOnly month,
        DateOnly postingDate)
    {
        Assert.Equal(1, await LedgerRowsAsync(shop, customerId));
        Assert.Equal(postingDate, await ScalarAsync<DateOnly>(
            "SELECT entry_date FROM customer_ledger_entries WHERE shop_id = @shop AND customer_id = @customer",
            ("shop", shop.ShopId), ("customer", customerId)));
        Assert.Equal(2, await ScalarAsync<int>(
            "SELECT state FROM posting_periods WHERE shop_id = @shop AND start_date = @start", ("shop", shop.ShopId), ("start", month)));

        // Schedule B: the close holds the period row; the posting waits, then is refused and writes nothing.
        using (var reopened = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/posting-periods/{MonthKey(month)}/reopen",
            Transition("one more", "race-reopen")))
        {
            Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        }
    }

    [Fact]
    public async Task Fence_AndTransitionLock_PutBackTheCallersLockBudget()
    {
        using var shop = await OpenShopAsync();
        var month = ClosedMonth();

        await using (var withBudget = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            await withBudget.SetLockTimeoutAsync("7s");
            Assert.False((await withBudget.AuthorizeAsync(shop.ShopId, month.AddDays(3))).IsError);
            Assert.Equal("7s", await withBudget.LockTimeoutAsync());
            await withBudget.RollbackAsync();
        }

        await using (var withDefault = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            var before = await withDefault.LockTimeoutAsync();
            Assert.False((await withDefault.AuthorizeAsync(shop.ShopId, month.AddDays(3))).IsError);
            Assert.Equal(before, await withDefault.LockTimeoutAsync());
            await withDefault.RollbackAsync();
        }

        await using (var transition = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            await transition.SetLockTimeoutAsync("7s");
            await transition.LockForTransitionAsync(shop.ShopId, month);
            Assert.Equal("7s", await transition.LockTimeoutAsync());
            await transition.RollbackAsync();
        }
    }

    [Fact]
    public async Task Fence_WaitingOnAClose_ReturnsBusyAfterTheBudget()
    {
        using var shop = await OpenShopAsync();
        var month = ClosedMonth();
        await using (var warm = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            Assert.False((await warm.AuthorizeAsync(shop.ShopId, month.AddDays(3))).IsError);
            await warm.CommitAsync();
        }

        await using var closeTx = await PostingTx.BeginAsync(_factory.Services, shop.ShopId);
        await closeTx.CloseAsync(shop, month);

        await using var posting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await posting.AuthorizeAsync(shop.ShopId, month.AddDays(3));
        watch.Stop();

        Assert.True(result.IsError);
        Assert.Equal(ErrorType.Conflict, result.FirstError.Type);
        Assert.Equal("PostingPeriod.Busy", result.FirstError.Code);
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(15));
        await posting.RollbackAsync();
        await closeTx.RollbackAsync();
    }

    [Fact]
    public async Task Close_WaitingOnAPosting_ReturnsBusyAfterTheBudget()
    {
        using var shop = await OpenShopAsync();
        var month = ClosedMonth();

        await using var posting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId);
        Assert.False((await posting.AuthorizeAsync(shop.ShopId, month.AddDays(3))).IsError);

        using var response = await SendAsync(
            shop,
            HttpMethod.Post,
            $"/api/posting-periods/{MonthKey(month)}/close",
            Transition("books final", "busy-close"))
            .WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("PostingPeriod.Busy", body.RootElement.GetRawText(), StringComparison.Ordinal);
        await posting.RollbackAsync();
    }

    [Fact]
    public async Task PostingAfterClosedCheck_CannotCommitLate()
    {
        using var shop = await OpenShopAsync();
        var customerId = await AddCustomerAsync(shop);
        var month = ClosedMonth();
        var postingDate = month.AddDays(9);

        // The month's row is committed first, so the probe below can see and try to lock it.
        await using (var warm = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            Assert.False((await warm.AuthorizeAsync(shop.ShopId, postingDate)).IsError);
            await warm.CommitAsync();
        }

        Task<HttpResponseMessage> closing;
        DateTimeOffset beforeCommit;
        await using (var posting = await PostingTx.BeginAsync(_factory.Services, shop.ShopId))
        {
            // Authorized against an open month, then slow: it has not written or committed yet.
            Assert.False((await posting.AuthorizeAsync(shop.ShopId, postingDate)).IsError);
            await posting.AddLedgerAsync(shop, customerId, postingDate);

            closing = Task.Run(
                () => SendAsync(
                    shop,
                    HttpMethod.Post,
                    $"/api/posting-periods/{MonthKey(month)}/close",
                    Transition("books final", "late-a")));
            await WaitUntilBlockedOnPeriodAsync(Waiter.Close);
            Assert.False(closing.IsCompleted);

            // Direct proof the close cannot take the row: a second locker with a short lock_timeout fails.
            await using var probe = new NpgsqlConnection(_factory.MigratorConnectionString);
            await probe.OpenAsync();
            await using var probeTx = await probe.BeginTransactionAsync();
            await using (var timeout = new NpgsqlCommand("SET LOCAL lock_timeout = '300ms'", probe, probeTx))
            {
                await timeout.ExecuteNonQueryAsync();
            }

            await using var lockRow = new NpgsqlCommand(
                "SELECT id FROM posting_periods WHERE shop_id = @shop AND start_date = @start FOR UPDATE", probe, probeTx);
            lockRow.Parameters.AddWithValue("shop", shop.ShopId);
            lockRow.Parameters.AddWithValue("start", month);
            var timedOut = await Assert.ThrowsAsync<PostgresException>(() => lockRow.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, timedOut.SqlState);

            beforeCommit = DateTimeOffset.UtcNow;
            await posting.CommitAsync();
        }

        using var response = await closing.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var closedAt = await ScalarAsync<DateTimeOffset>(
            "SELECT occurred_at FROM posting_period_events WHERE shop_id = @shop AND action = 1", ("shop", shop.ShopId));
        Assert.True(closedAt >= beforeCommit, $"close recorded {closedAt:O} before the posting committed ({beforeCommit:O})");

        // The posting survived, and no row of the month was created after the close was recorded.
        Assert.Equal(1, await LedgerRowsAsync(shop, customerId));
        Assert.Equal(0, await ScalarAsync<long>(
            """
            SELECT count(*) FROM customer_ledger_entries l
            JOIN posting_periods p ON p.shop_id = l.shop_id AND l.entry_date BETWEEN p.start_date AND p.end_date
            JOIN posting_period_events e ON e.posting_period_id = p.id AND e.action = 1
            WHERE l.shop_id = @shop AND l.created_at > e.occurred_at
            """,
            ("shop", shop.ShopId)));
    }
}
