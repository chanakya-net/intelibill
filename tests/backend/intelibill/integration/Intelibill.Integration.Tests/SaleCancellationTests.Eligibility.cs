using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Intelibill.Domain.Entities;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Intelibill.Application.Common.Time;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Intelibill.Infrastructure.Options;

namespace Intelibill.Integration.Tests;

public sealed partial class SaleCancellationTests
{
    [Theory]
    [InlineData("goods", 400)]
    [InlineData("cash", 400)]
    [InlineData("reason", 400)]
    [InlineData("key", 400)]
    [InlineData("zero-version", 400)]
    [InlineData("stale-version", 409)]
    [InlineData("unexpected-cash", 400)]
    public async Task InvalidRequestAndStaleVersion_DoNotPost(string change, int status)
    {
        var s = await SeedAsync(change == "unexpected-cash" ? 0m : 200m);
        var result = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s,
            key: change == "key" ? " " : "valid-key",
            version: change == "zero-version" ? 0u : change == "stale-version" ? uint.MaxValue : null,
            goods: change != "goods",
            cash: change == "cash" ? false : change == "unexpected-cash" ? true : null,
            reason: change == "reason" ? " x " : "Mistaken entry"));
        Assert.Equal(status, (int)result.StatusCode);
        await AssertUntouchedAsync(s);
    }

    [Fact]
    public async Task DefaultConfiguration_DisablesNewPostingButAllowsEligiblePreview()
    {
        // Each test owns a fresh factory; no test override or seed has enabled posting.
        var options = factory.Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue;
        Assert.False(options.Enabled);
        Assert.Empty(options.AllowedShopIds);

        var s = await SeedAsync(enablePosting: false);
        var preview = await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var body = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("eligible").GetBoolean());
        Assert.False(body.GetProperty("postingEnabled").GetBoolean());

        var result = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        Assert.Equal(
            "SaleCancellation.PostingDisabled",
            (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        await AssertUntouchedAsync(s);
    }

    [Fact]
    public async Task Preview_IsReadOnly_AndDisabledPostingNeedsBothGates()
    {
        var s = await SeedAsync();
        var options = factory.Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue;
        options.Enabled = false;
        var preview = await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var p = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(p.GetProperty("eligible").GetBoolean());
        Assert.False(p.GetProperty("postingEnabled").GetBoolean());
        var result = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        options.Enabled = true;
        options.AllowedShopIds = [];
        result = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        await AssertUntouchedAsync(s);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().PostingPeriods.ToListAsync());
    }

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task SameKeyReplays_AfterDisableAndClosure_ChangedPayloadConflicts_DifferentKeyAlreadyCancelled()
#pragma warning restore CA1506
    {
        var s = await SeedAsync(80m);
        var first = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s, reason: "  Mistaken entry  "));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await first.Content.ReadFromJsonAsync<JsonElement>();
        factory.Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue.Enabled = false;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var period = await db.PostingPeriods.SingleAsync();
            Assert.False(period.Close(s.ActorId, DateTimeOffset.UtcNow, period.EndDate.AddDays(1), "Closed after cancellation").IsError);
            await db.SaveChangesAsync();
        }
        var replay = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(body.GetProperty("id").GetGuid(), (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        var recovery = await s.Client.GetAsync("/api/financial-operations/sale-cancellation/cancel-key");
        Assert.Equal(HttpStatusCode.OK, recovery.StatusCode);
        var mismatch = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s, reason: "Changed reason"));
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Contains("Operation.PayloadMismatch", await mismatch.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        factory.Services.GetRequiredService<IOptionsMonitor<SaleCancellationOptions>>().CurrentValue.Enabled = true;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var period = await db.PostingPeriods.SingleAsync();
            period.Reopen(s.ActorId, DateTimeOffset.UtcNow, "Reopen for test");
            await db.SaveChangesAsync();
        }
        var another = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s, key: "other-key"));
        Assert.Equal(HttpStatusCode.Conflict, another.StatusCode);
        Assert.Contains("SaleCancellation.AlreadyCancelled", await another.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Single(await finalDb.Set<SaleCancellation>().ToListAsync());
        Assert.Equal(10m, (await finalDb.InventoryBatches.SingleAsync()).Quantity);
        Assert.Equal(
            120m,
            (await finalDb.CustomerLedgerEntries.SingleAsync(x => x.EntryType == CustomerLedgerEntryType.SaleCancellationCredit)).Amount);
    }

    [Theory]
    [InlineData("no-document", "SnapshotMismatch")]
    [InlineData("tax", "TaxInvoiceBlocked")]
    [InlineData("offline", "OfflineOriginBlocked")]
    [InlineData("old-month", "OtherMonthBlocked")]
    [InlineData("closed", "ClosedMonthBlocked")]
    [InlineData("credit", "CreditRestorationRequired")]
    [InlineData("mismatch", "SnapshotMismatch")]
    [InlineData("voided-batch", "StockLinksInvalid")]
    public async Task PolicyRefusals_HaveReasonsAndNoEffects(string variant, string reason)
    {
        var s = await SeedAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            if (variant == "no-document")
            {
                await db.Database.ExecuteSqlAsync($"update sales set invoice_document=null where id={s.Sale.Id}");
            }

            if (variant == "tax")
            {
                await db.Database.ExecuteSqlAsync(
                    $$"""
                    update sales set invoice_document=jsonb_set(invoice_document,'{documentType}','"TaxInvoice"')
                    where id={{s.Sale.Id}}
                    """);
            }

            if (variant == "offline")
            {
                await db.Database.ExecuteSqlAsync($"update sales set source=2 where id={s.Sale.Id}");
            }

            if (variant == "old-month")
            {
                await db.Database.ExecuteSqlAsync(
                    $"update sales set business_date=business_date - interval '1 month' where id={s.Sale.Id}");
            }

            if (variant == "credit")
            {
                await db.Database.ExecuteSqlAsync($"update sales set credit_note_applied_amount=10 where id={s.Sale.Id}");
            }

            if (variant == "mismatch")
            {
                await db.Database.ExecuteSqlAsync($"update sales set total_amount=201 where id={s.Sale.Id}");
            }

            if (variant == "voided-batch")
            { var b = await db.InventoryBatches.SingleAsync(); b.Void(s.ActorId); await db.SaveChangesAsync(); }
            if (variant == "closed")
            {
                var p = PostingPeriod.Open(s.ShopId, s.Sale.BusinessDate);
                p.Close(s.ActorId, DateTimeOffset.UtcNow, p.EndDate.AddDays(1), "Closed test");
                db.Add(p);
                await db.SaveChangesAsync();
            }
        }
        // Read current token, so the policy rather than stale-version check decides the result.
        uint version;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            version = (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Sales.SingleAsync()).Version;
        }

        var preview = await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Contains(reason, await preview.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var result = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s, version: version));
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        await AssertUntouchedAsync(s, variant == "voided-batch" ? 0m : 8m);
    }

    [Theory]
    [InlineData("unallocated")]
    [InlineData("allocated")]
    [InlineData("account-only")]
    public async Task CollectionsRequireReview_ForUnallocatedAndAllocatedReceipts(string collection)
    {
        var s = await SeedAsync(0m);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var payment = CustomerLedgerEntry.Create(
                s.ShopId,
                s.CustomerId,
                null,
                CustomerLedgerEntryType.PaymentReceived,
                20m,
                s.Sale.BusinessDate,
                null,
                s.ActorId).Value;
            var receipt = PaymentReceipt.Record(
                s.ShopId,
                PaymentPartyType.Customer,
                s.CustomerId,
                20m,
                ReceiptTenderMethod.Cash,
                null,
                null,
                s.Sale.BusinessDate,
                DateTimeOffset.UtcNow,
                null,
                payment.Id,
                null,
                s.ActorId).Value;
            db.Add(payment);
            if (collection != "account-only")
            {
                db.Add(receipt);
            }

            if (collection == "allocated")
            {
                db.Add(PaymentAllocation.Create(receipt, s.Sale.Id, 20m, s.ActorId).Value);
            }

            await db.SaveChangesAsync();
        }
        var preview = await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null);
        Assert.Contains("CollectionsRequireReview", await preview.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var response = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await AssertUntouchedAsync(s);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturnHistory_IncludingVoided_BlocksCancellation(bool voided)
    {
        var s = await SeedAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var line = s.Sale.Items[0];
            var now = DateTimeOffset.UtcNow;
            var returned = SaleReturn.Record(
                s.ShopId,
                s.Sale.Id,
                "RET-TEST",
                now,
                BusinessDay.InDefaultZone(now),
                s.ActorId,
                null,
                100m,
                0m,
                100m,
                ReturnPayoutDestination.Refund,
                100m,
                0m,
                null,
                null,
                [new(s.ShopId, line.Id, 1m, SaleReturnCondition.Restockable, 60m, 100m, 0m, false, 100m, 100m, 100m, 0m, null)]).Value;
            if (voided)
            {
                returned.Void(now, s.Sale.BusinessDate, s.ActorId, "Voided return");
            }

            db.Add(returned);
            await db.SaveChangesAsync();
        }
        var response = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("ReturnHistoryBlocked", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await AssertUntouchedAsync(s);
    }

    [Fact]
    public async Task StaffAndForeignTenant_CannotReplayOrRecover()
    {
        var s = await SeedAsync();
        var committed = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(HttpStatusCode.OK, committed.StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            (await db.ShopMemberships.SingleAsync(x => x.ShopId == s.ShopId)).SetRole(ShopRole.Staff);
            await db.SaveChangesAsync();
            var email = (await db.Users.SingleAsync(x => x.Id == s.ActorId)).Email;
            s.Client.DefaultRequestHeaders.Authorization = null;
            var login = await s.Client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password = "Pass123!Aa" });
            login.EnsureSuccessStatusCode();
            var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
            s.Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        }
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await s.Client.GetAsync("/api/financial-operations/sale-cancellation/cancel-key")).StatusCode);
        var foreign = await SeedAsync();
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await foreign.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s))).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await foreign.Client.GetAsync("/api/financial-operations/sale-cancellation/cancel-key")).StatusCode);
    }

    [Fact]
    public async Task DatabaseFailure_RollsBackAllEffectsAndReceipt()
    {
        var s = await SeedAsync(80m);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                "CREATE FUNCTION cancellation_test_fail() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE " +
                "EXCEPTION 'test serialization failure' USING ERRCODE='40001'; END $$; CREATE TRIGGER " +
                "cancellation_test_fail BEFORE INSERT ON sale_cancellations FOR EACH ROW EXECUTE FUNCTION " +
                "cancellation_test_fail();");
        }
        try
        {
            var response = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await AssertUntouchedAsync(s);
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Empty(
                await db.CustomerLedgerEntries.Where(x => x.EntryType == CustomerLedgerEntryType.SaleCancellationCredit).ToListAsync());
        }
        finally
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
                "DROP TRIGGER cancellation_test_fail ON sale_cancellations; DROP FUNCTION cancellation_test_fail();");
        }
        // The same exact operation remains safe to retry after the rolled-back failure.
        Assert.Equal(HttpStatusCode.OK, (await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s))).StatusCode);
    }

    [Fact]
    public async Task ConcurrentDifferentKeys_PostExactlyOnce()
    {
        var s = await SeedAsync(80m);
        var responses = await Task.WhenAll(
            s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s, key: "one")),
            s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s, key: "two")));
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, x => x.StatusCode == HttpStatusCode.Conflict);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Single(await db.Set<SaleCancellation>().ToListAsync());
        Assert.Single(await db.OperationReceipts.ToListAsync());
        Assert.Equal(10m, (await db.InventoryBatches.SingleAsync()).Quantity);
    }

    [Theory]
    [InlineData("2026-11-30T18:29:59Z", true)]
    [InlineData("2026-11-30T18:30:00Z", false)]
    public async Task IstMidnightMonthBoundary_UsesCapturedShopDay(string instant, bool eligible)
    {
        factory.Services.GetRequiredService<SettableClock>().Now = DateTimeOffset.Parse(
            "2026-11-08T10:00:00Z",
            System.Globalization.CultureInfo.InvariantCulture);
        var s = await SeedAsync();
        factory.Services.GetRequiredService<SettableClock>().Now = DateTimeOffset.Parse(
            instant,
            System.Globalization.CultureInfo.InvariantCulture);
        var p = await s.Client.PostAsync($"/api/sales/{s.Sale.Id}/cancellation-preview", null);
        Assert.Equal(HttpStatusCode.OK, p.StatusCode);
        Assert.Equal(eligible, (await p.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("eligible").GetBoolean());
        var response = await s.Client.PostAsJsonAsync($"/api/sales/{s.Sale.Id}/cancellations", Request(s));
        Assert.Equal(eligible ? HttpStatusCode.OK : HttpStatusCode.Conflict, response.StatusCode);
        if (!eligible)
        {
            await AssertUntouchedAsync(s);
        }
        else
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("2026-11-30", body.GetProperty("businessDate").GetString());
            Assert.Equal(
                DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture),
                body.GetProperty("cancelledAt").GetDateTimeOffset());
        }
    }
}
