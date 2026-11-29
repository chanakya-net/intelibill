using System.Net;
using System.Text.Json;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class RefundApprovalTests
{
    [Fact]
    public async Task ConcurrentEffectiveTreatmentsWaitForTheAccountAndNameOneTermRevision()
    {
        await using var fixture = await StartAsync(database, Instant);
        var (package, first, confirmation, order) = await RequestedAsync(fixture, 6000L);
        var second = await RequestRefundAsync(package, order, confirmation, 6000L);
        var (alpha, beta) = await TwoSessionsAsync(fixture);
        using var sessions = new Disposables(alpha, beta);
        var (early, late) = (Instant.AddDays(9), Instant.AddDays(10));

        // Both operators review revision 0 of the same paid term, each ending its access at a different instant.
        var firstPreview = await PreviewAsync(alpha, package.Account, first, 1000L, "EndAt", late);
        var secondPreview = await PreviewAsync(beta, package.Account, second, 1000L, "EndAt", early);

        // A third transaction holds the billing account fence; both approvals must wait behind it.
        Task<HttpResponseMessage> one, two;
        long blocked;
        await using (var holder = await HoldAccountAsync(fixture, package.Account))
        {
            one = ApproveAsync(alpha, package.Account, first, Command(firstPreview, 1000L, "EndAt", late));
            two = ApproveAsync(beta, package.Account, second, Command(secondPreview, 1000L, "EndAt", early));
            blocked = await holder.WaitForBlockedAsync(2);
            Assert.Equal(2L, blocked);
            Assert.Equal(0L, await fixture.CountAsync("refund_access_decisions"));
        }

        using var a = await one;
        using var b = await two;
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], new[] { a.StatusCode, b.StatusCode }.Order().ToArray());
        var loser = a.StatusCode == HttpStatusCode.Conflict ? a : b;
        Assert.Equal("Refund.PreviewStale", (await JsonDocument.ParseAsync(await loser.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("code").GetString());

        // Exactly one effective decision holds the term's first revision; nothing else was written.
        Assert.Equal(1L, await fixture.CountAsync("refund_approvals"));
        Assert.Equal(1L, await fixture.CountAsync("refund_access_decisions"));
        Assert.Equal(1L, await fixture.CountAsync("refund_access_decisions", "treatment = 'EndAt' AND term_revision = 1"));
        Assert.Equal(1L, await fixture.CountAsync("refund_attempts"));
        Assert.Equal(1L, await fixture.CountAsync("refund_work"));
    }
}
