using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SubscriptionRenewalTests
{
    [Fact]
    public async Task RenewedImportedPackageSupportsCancellationAndWithdrawal()
    {
        var importedStart = Utc("2027-01-31T04:30:00Z");
        var importedEnd = Utc("2027-02-28T04:30:00Z");
        await using var fixture = await StartAsync(database, importedEnd.AddDays(-2));
        var payer = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        var second = await AccessStatusFixture.SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await AccessStatusFixture.CreateAccountAsync(payer.Client);
        var imported = await AccessStatusFixture.SeedTermAsync(fixture.Hosts, account, new(importedStart, importedEnd,
            AnchorLocal: "2027-01-31 10:00:00", Grouped: true, Capacity: 3));
        foreach (var shop in new[] { payer, second })
        {
            await AccessStatusFixture.AffiliateAsync(fixture.Hosts, account, payer.UserId, shop.ShopId, shop.UserId,
                imported, importedStart, importedEnd);
        }

        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Checkout.Trial);
        var package = new Package(payer, account, [payer, second], plan);

        var originalPath = ScheduledCancellationTests.CancellationPath(account, imported);
        var oldPreview = await ScheduledCancellationFixture.PreviewAsync(payer, originalPath);
        var oldSchedule = ScheduledCancellationTests.Accept(oldPreview, Guid.NewGuid());
        var original = await PostCancellationAsync(package, originalPath, oldSchedule);
        var originalWithdrawalPath = CancellationWithdrawalTests.WithdrawalPath(account, imported);
        var oldWithdrawal = CancellationWithdrawalTests.Withdraw(original.GetProperty("cancellation"), Guid.NewGuid());
        var withdrawn = await PostCancellationAsync(package, originalWithdrawalPath, oldWithdrawal);
        var stalePreview = await ScheduledCancellationFixture.PreviewAsync(payer, originalPath);

        var (_, paid) = await RenewAsync(package, imported, "Month");
        SimulatorPurchaseFixture.AssertStatus(paid, "Verified", "Fulfilled", "Applying");
        var successor = paid.GetProperty("termId").GetGuid();
        using var stale = await payer.Client.PostAsJsonAsync(originalPath, ScheduledCancellationTests.Accept(stalePreview, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(
            "Billing.CancellationConflict",
            (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(original.GetRawText(), (await PostCancellationAsync(package, originalPath, oldSchedule)).GetRawText());
        Assert.Equal(withdrawn.GetRawText(), (await PostCancellationAsync(package, originalWithdrawalPath, oldWithdrawal)).GetRawText());

        fixture.At(importedEnd);
        await AssertSuccessorCancellationAsync(fixture, package, successor);
    }

    private static async Task AssertSuccessorCancellationAsync(SubscriptionRenewalFixture fixture, Package package, Guid successor)
    {
        var path = ScheduledCancellationTests.CancellationPath(package.Account, successor);
        var preview = await ScheduledCancellationFixture.PreviewAsync(package.Payer, path);
        Assert.Equal(March31, preview.GetProperty("effectiveAt").GetDateTimeOffset());
        Assert.Equal(package.Shops.Select(shop => shop.ShopId).Order(),
            preview.GetProperty("affectedShops").EnumerateArray().Select(shop => shop.GetProperty("shopId").GetGuid()).Order());
        var accepted = await PostCancellationAsync(package, path, ScheduledCancellationTests.Accept(preview, Guid.NewGuid()));

        fixture.At(March31);
        foreach (var shop in package.Shops)
        {
            var expired = await ShopTermAsync(package, shop);
            Assert.Equal("Expired", expired.GetProperty("state").GetString());
            Assert.Null(expired.GetProperty("graceEndsAt").Deserialize<DateTimeOffset?>());
        }

        fixture.At(March31.AddMicroseconds(-1));
        await PostCancellationAsync(package, CancellationWithdrawalTests.WithdrawalPath(package.Account, successor),
            CancellationWithdrawalTests.Withdraw(accepted.GetProperty("cancellation"), Guid.NewGuid()));
        fixture.At(March31);
        foreach (var shop in package.Shops)
        {
            var grace = await ShopTermAsync(package, shop);
            Assert.Equal("Grace", grace.GetProperty("state").GetString());
            Assert.Equal(March31.AddDays(7), grace.GetProperty("graceEndsAt").GetDateTimeOffset());
        }
        var quote = await RenewalQuoteAsync(package, successor, "Month");
        Assert.Equal("PriorPaidThrough", quote.StartRule);
        Assert.Equal(March31, quote.PreviewStartsAt);
    }

    private static async Task<JsonElement> PostCancellationAsync(Package package, string path, object command)
    {
        using var response = await package.Payer.Client.PostAsJsonAsync(path, command);
        return await AccessStatusFixture.ReadAsync(response);
    }
}
