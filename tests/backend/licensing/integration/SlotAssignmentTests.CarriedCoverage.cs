using static Intelibill.Licensing.Integration.Tests.SubscriptionRenewalFixture;
using static Intelibill.Licensing.Integration.Tests.CapacityIncreaseQuoteTests;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class SlotAssignmentTests
{
    /// <summary>
    /// The fulfilment writers compute each paid link's carried coverage themselves: a purchased shop starts with its
    /// term, a slot link starts when its assignment applied, and a renewal keeps the prior link's values.
    /// </summary>
    [Fact]
    public async Task PaidLinksCarryTheirSlotCoverageIntoTheRenewal()
    {
        await using var fixture = await StartAsync(database, January31);
        var (p, term) = await PrepareAsync(fixture);
        var shop = p.Shops[2];
        var assignment = await AcceptSlotAsync(p, term, shop);
        var delivery = fixture.Checkout.Delivery;
        await delivery.DrainAsync(false);
        await delivery.DrainAsync(true);
        await delivery.DrainAsync(false);

        const string Plain = "coverage_from IS NULL AND slot_assignment_id IS NULL AND replacement_id IS NULL";
        string Slot(Guid linkTerm) => $"""
            term_id='{linkTerm}' AND shop_id='{shop.ShopId}' AND slot_assignment_id='{assignment}' AND replacement_id IS NULL
                AND coverage_from = (SELECT a.applied_at FROM public.coverage_slot_assignments a
                    WHERE a.assignment_id='{assignment}' AND a.state='Applied')
            """;
        Assert.Equal(2L, await fixture.CountAsync("payment_fulfilment_shops", $"term_id='{term}' AND {Plain}"));
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilment_shops", Slot(term)));

        SyncAt(fixture, February29.AddDays(-1));
        var (_, paid) = await RenewAsync(p, term, "Month");
        var successor = paid.GetProperty("termId").GetGuid();
        Assert.Equal(2L, await fixture.CountAsync("payment_fulfilment_shops", $"term_id='{successor}' AND {Plain}"));
        Assert.Equal(1L, await fixture.CountAsync("payment_fulfilment_shops", Slot(successor)));
        Assert.Equal(3L, await fixture.CountAsync("payment_fulfilment_shops", $"term_id='{successor}'"));
    }
}
