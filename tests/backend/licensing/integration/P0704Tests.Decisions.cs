using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static Intelibill.Licensing.Integration.Tests.P0308Fixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class P0704Tests
{
    [Fact]
    public async Task ShopOverviewExplainsBasisAtExactBoundariesWithExtendedTrialRevision()
    {
        await using var f = await P0210Fixture.StartAsync(database);
        var (owner, account) = await P0211Tests.StartTrialAsync(f);
        var manager = f.CatalogueManager!;
        var before = await ShopAccessAsync(manager, account, owner.ShopId);
        var path = P0211Tests.Path(account, owner.ShopId);
        var command = P0211Tests.Confirm(await P0211Tests.PreviewAsync(manager, path), Guid.NewGuid());
        foreach (var status in new[] { HttpStatusCode.Created, HttpStatusCode.OK })
        {
            using var saved = await P0212Fixture.PostAsync(manager, path, command);
            Assert.Equal(status, saved.StatusCode);
            var after = await ShopAccessAsync(manager, account, owner.ShopId);
            Assert.NotEqual(before.Body.GetProperty("accessEndsAt").GetString(), after.Body.GetProperty("accessEndsAt").GetString());
            var extension = Assert.Single(await ItemsAsync(manager, TimelinePath(account)), row => Kind(row) == "TrialExtended");
            var decision = Assert.Single(after.Body.GetProperty("revision").GetProperty("decisions").EnumerateArray(),
                row => row.GetProperty("source").GetString() == "trial-extension");
            Assert.Equal(("trial-extension", Id(extension), extension.GetProperty("revision").GetInt64()),
                (decision.GetProperty("source").GetString(), decision.GetProperty("id").GetGuid(),
                    decision.GetProperty("revision").GetInt64()));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TimelinePagesImmutableDecisionsAcrossScopesAfterSlotHandoff(bool capacityIncrease)
    {
        using var key = TestRsaKeys.Create(TestRsaKeyPurpose.General);
        var start = capacityIncrease ? P0601Tests.January31 : P0601Tests.January31.AddMonths(-1);
        await using var f = await P0606Tests.StartPermitFixtureAsync(database, key, start);
        var (package, term) = capacityIncrease ? await P0606Tests.PrepareWithTradingNorthAsync(f) : await RenewThreeShopsAsync(f);
        var manager = f.Checkout.Trial.CatalogueManager!;
        var account = package.Account;
        var north = package.Shops[2].ShopId;
        var south = package.Shops[3].ShopId;
        if (capacityIncrease) await IncreaseAsync(f, package, term);
        else await CancelAndWithdrawAsync(package, term);
        var before = await FrozenDecisionsAsync(manager, account);
        var expected = package.Shops.Take(3).Select(shop => shop.ShopId).Order().ToArray();
        Assert.All(before, row => Assert.Equal(expected, row.GetProperty("shopIds").EnumerateArray().Select(id => id.GetGuid())));
        if (!capacityIncrease) await AssertWithdrawalRevisionAsync(manager, account, north, before);

        var permit = await P0606Tests.IssueRealPermitAsync(f, package.Shops[2], P0606Tests.EarlyStart, true);
        var id = await P0606Tests.CreateConsentedExceptionAsync(f, package, term, P0606Tests.EarlyStart,
            permit.ValidUntil, "CourtesyBridge", permit.ValidUntil, memberAllowance: capacityIncrease ? 6 : 5);
        using var approval = await P0606Tests.AdminApproveAsync(manager, account, id, Guid.NewGuid(),
            await P0606Tests.AdminPreviewAsync(manager, account, id), "Approve the reviewed branch replacement.");
        Assert.True(approval.StatusCode == HttpStatusCode.Created, await approval.Content.ReadAsStringAsync());
        await P0606Tests.DrainExceptionProtocolAsync(f);
        f.At(permit.ValidUntil);
        foreach (var rows in new[] { await FrozenDecisionsAsync(manager, account), await FrozenDecisionsAsync(manager, account, north) })
            Assert.Equal(before.Select(row => row.GetRawText()), rows.Select(row => row.GetRawText()));
        var incoming = await ItemsAsync(manager, TimelinePath(account, south));
        Assert.Contains(incoming, row => Kind(row) == "CoverageHandoff" && row.GetProperty("exceptionId").GetGuid() == id);
        Assert.DoesNotContain(incoming, IsFrozenDecision);
    }

    private static async Task IncreaseAsync(P0308Fixture f, Package package, Guid term)
    {
        var order = await P0602Tests.IncreaseSeatsAsync(f, package, term, P0601Tests.February29, capacity: 3);
        await P0309Tests.DrainAsync(f);
        await PayAsync(package, order);
        await P0309Tests.DrainAsync(f);
        await P0309Tests.DrainAsync(f);
        Assert.Equal(1L, await f.CountAsync("capacity_increases", $"order_id='{order.OrderId}' AND state='Applied'"));
        await CompareCapacityReadersAsync(f, package.Account, order.OrderId);
    }

    private static async Task CompareCapacityReadersAsync(P0308Fixture f, Guid account, Guid order)
    {
        var catalogue = f.Checkout.Trial.Catalogue;
        using var owner = await catalogue.SignInOwnerAsync();
        using var support = await SignInRoleAsync(f.Checkout.Delivery, owner, "support", "p0704-capacity-support@example.test");
        var manager = f.Checkout.Trial.CatalogueManager!;
        var rows = await ItemsAsync(manager, TimelinePath(account));
        var change = Assert.Single(rows, row => Kind(row) == "CapacityIncreased");
        Assert.False(change.TryGetProperty("commercial", out _));
        Assert.DoesNotContain(order.ToString("D"), change.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var operational = Assert.Single(await ItemsAsync(support, TimelinePath(account)), row => Kind(row) == "CapacityIncreased");
        Assert.Equal(change.GetRawText(), operational.GetRawText());
        const string email = "p0704-capacity-finance@example.test";
        var seed = await catalogue.EnrollOperatorAsync(owner, email);
        foreach (var grants in new[] { new[] { "billing" }, new[] { "billing", "licensing-manager" } })
        {
            await P0206Fixture.GrantAsync(owner, email, grants);
            using var finance = await catalogue.SignInOperatorAsync(seed, email);
            var decision = Assert.Single(await ItemsAsync(finance, TimelinePath(account)), row => Kind(row) == "CapacityIncreased");
            Assert.Equal(order, decision.GetProperty("commercial").GetProperty("orderId").GetGuid());
            Assert.Equal(Id(change), Id(decision));
        }
    }

    private static async Task CancelAndWithdrawAsync(Package package, Guid term)
    {
        var account = package.Account;
        var cancellation = await P0216Tests.ScheduleAsync(package.Payer, account, term);
        using var withdrawn = await package.Payer.Client.PostAsJsonAsync(P0216Tests.WithdrawalPath(account, term),
            P0216Tests.Withdraw(cancellation, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
    }

    private static async Task AssertWithdrawalRevisionAsync(P0110CookieBrowser manager, Guid account, Guid north, JsonElement[] before)
    {
        var withdrawal = Assert.Single(before, row => Kind(row) == "CancellationWithdrawn");
        var revision = (await ShopAccessAsync(manager, account, north)).Body.GetProperty("revision").GetProperty("decisions");
        Assert.Contains(revision.EnumerateArray(), row => row.GetProperty("id").GetGuid() == Id(withdrawal));
    }

    private static async Task<(Package, Guid)> RenewThreeShopsAsync(P0308Fixture f)
    {
        var package = await f.PackageAsync(4, ["Central", "East", "North", "South"], tradingIndex: 2);
        var covered = package with { Shops = package.Shops[..3] };
        var (_, original) = await PurchaseAsync(covered, "Month");
        await P0309Tests.DrainAsync(f);
        f.At(P0601Tests.January31);
        var (_, renewed) = await RenewAsync(covered, original, "Month");
        var term = renewed.GetProperty("termId").GetGuid();
        await P0309Tests.DrainAsync(f);
        f.At(P0606Tests.EarlyStart);
        return (package, term);
    }

    private static async Task<JsonElement[]> FrozenDecisionsAsync(P0110CookieBrowser manager, Guid account, Guid? shop = null)
    {
        var rows = (await ItemsAsync(manager, TimelinePath(account, shop))).Where(IsFrozenDecision).ToArray();
        Assert.True(rows.Select(Kind).SequenceEqual(["CapacityIncreased"])
            || rows.Select(Kind).Order().SequenceEqual(["CancellationScheduled", "CancellationWithdrawn"]));
        return rows;
    }

    private static bool IsFrozenDecision(JsonElement row) =>
        Kind(row) is "CapacityIncreased" or "CancellationScheduled" or "CancellationWithdrawn";
}
