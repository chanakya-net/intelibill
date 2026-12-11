using System.Net;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class TrialExtensionTests
{
    [Fact]
    public async Task StalePreviewsAndChangedPayloadsConflict()
    {
        await using var fixture = await ShopTrialFixture.StartAsync(database);
        var (owner, account) = await StartTrialAsync(fixture);
        var manager = fixture.CatalogueManager!;
        var path = Path(account, owner.ShopId);
        var command = Confirm(await PreviewAsync(manager, path), Guid.NewGuid());
        using (var changed = await ComplimentaryGrantFixture.PostAsync(manager, path, command with { Reason = "Changed explanation" }))
        {
            Assert.Equal("TrialExtension.VersionConflict", await CatalogueAdminFixture.CodeAsync(changed));
        }

        using (var written = await ComplimentaryGrantFixture.PostAsync(manager, path, command))
        {
            Assert.Equal(HttpStatusCode.Created, written.StatusCode);
        }

        using (var different = await ComplimentaryGrantFixture.PostAsync(manager, path, command with { ReviewReference = "EVAL-858" }))
        {
            Assert.Equal("TrialExtension.PayloadMismatch", await CatalogueAdminFixture.CodeAsync(different));
        }

        using (var stale = await ComplimentaryGrantFixture.PostAsync(manager, path, command with { OperationKey = Guid.NewGuid() }))
        {
            Assert.Equal("TrialExtension.VersionConflict", await CatalogueAdminFixture.CodeAsync(stale));
        }

        var next = await ApproveAsync(fixture, account, owner.ShopId, End.AddDays(1));
        Assert.Equal(2, next.GetProperty("extendedVersion").GetInt64());
        Assert.Equal(End, next.GetProperty("previousEndsAt").GetDateTimeOffset());
        fixture.Hosts.StatusClock.Now = End.AddDays(2);
        using var replay = await ComplimentaryGrantFixture.PostAsync(manager, path, command);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(End, (await CatalogueAdminFixture.BodyAsync(replay)).GetProperty("endsAt").GetDateTimeOffset());
        Assert.Equal(2L, await fixture.CountAsync("trial_extension_receipts"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompetingApprovalsCommitExactlyOneExtensionPerVersion(bool sameKey)
    {
        await using var fixture = await ShopTrialFixture.StartAsync(database);
        var (owner, account) = await StartTrialAsync(fixture);
        var path = Path(account, owner.ShopId);
        var manager = fixture.CatalogueManager!;
        using var second = await fixture.Catalogue.SignInOperatorAsync(fixture.CatalogueManagerSeed!);
        var command = Confirm(await PreviewAsync(manager, path), Guid.NewGuid());
        var competing = sameKey ? command : command with { OperationKey = Guid.NewGuid() };
        var fences = new ComplimentaryGrantFixture(fixture.Catalogue, fixture.Hosts.StatusClock);
        await using var fence = await ComplimentaryGrantTests.HoldAccountFenceAsync(fences, account);
        var firstWrite = ComplimentaryGrantFixture.PostAsync(manager, path, command);
        var secondWrite = ComplimentaryGrantFixture.PostAsync(second, path, competing);
        try
        {
            await ComplimentaryGrantTests.WaitForAdvisoryWaitersAsync(fences, fence.Connection.ProcessID, 2);
        }
        finally
        {
            await fence.Transaction.CommitAsync();
        }

        using var first = await firstWrite;
        using var last = await secondWrite;
        Assert.Contains(HttpStatusCode.Created, new[] { first.StatusCode, last.StatusCode });
        var duplicate = first.StatusCode == HttpStatusCode.Created ? last : first;
        Assert.Equal(sameKey ? HttpStatusCode.OK : HttpStatusCode.Conflict, duplicate.StatusCode);
        if (sameKey)
        {
            Assert.Equal(await first.Content.ReadAsStringAsync(), await last.Content.ReadAsStringAsync());
        }
        else
        {
            Assert.Equal("TrialExtension.VersionConflict", await CatalogueAdminFixture.CodeAsync(duplicate));
        }

        Assert.Equal(1L, await fixture.CountAsync("trial_extension_receipts"));
    }
}
