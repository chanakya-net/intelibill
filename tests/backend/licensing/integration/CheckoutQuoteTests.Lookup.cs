using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CheckoutQuoteTests
{
    [Fact]
    public async Task ReadableReferencesDistinguishOrdersAndProtectTheAccountHistory()
    {
        await using var fixture = await StartCheckoutAsync(database, new BillingDelegationClock { Now = ShopTrialFixture.Start });
        var (payer, account, command) = await PrepareAsync(fixture);
        using var created = await payer.Client.PostAsJsonAsync(OrdersPath(account), command);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<JsonElement>();
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectPaths.Root,
            "tests/contracts/licensing/billing-lookups-v1.json")));
        var spec = contract.RootElement;
        var path = spec.GetProperty("merchantOrderPath").GetString()!.Replace("{account}", account.ToString("D"), StringComparison.Ordinal);
        Assert.Equal(BillingLookupsV1.History, spec.GetProperty("action").GetString());
        Assert.Equal(BillingLookupsV1.PageSize, spec.GetProperty("pageSize").GetInt32());
        Assert.Equal(BillingLookupsV1.MaxRequestBytes, spec.GetProperty("maxRequestBytes").GetInt32());
        Assert.Equal(BillingLookupsV1.MaxPageBytes, spec.GetProperty("maxMerchantPageBytes").GetInt32());
        using var page = await payer.Client.PostAsJsonAsync(path, new { query = "" });
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var json = await page.Content.ReadFromJsonAsync<JsonElement>();
        var item = Assert.Single(json.GetProperty("items").EnumerateArray());
        Assert.Equal(spec.GetProperty("orderFields").EnumerateArray().Select(field => field.GetString()).Order(),
            item.EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal(order.GetProperty("orderId").GetGuid(), item.GetProperty("id").GetGuid());
        var reference = order.GetProperty("reference").GetString();
        Assert.Matches("^ORD-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}$", reference);
        Assert.Equal(reference, item.GetProperty("reference").GetString());
        using var replay = await payer.Client.PostAsJsonAsync(OrdersPath(account), command);
        Assert.Equal(reference, (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reference").GetString());
        var outsider = await SignInAsync(fixture.Hosts);
        using var refused = await outsider.Client.PostAsJsonAsync(path, new { query = reference });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }
}
