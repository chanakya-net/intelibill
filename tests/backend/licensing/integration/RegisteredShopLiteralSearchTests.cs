using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Licensing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class RegisteredShopLiteralSearchTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task NamePrefixesTreatWildcardsAndBackslashesAsLiteralsAfterNormalization()
    {
        await using var fixture = await CreateSut();
        var person = await AccessStatusFixture.SignInAsync(fixture.Hosts);
        using var merchant = person.Client;
        var catalogue = fixture.Trial.Catalogue;
        await catalogue.GrantAsync(AuditHistoryTests.Invitee, "shop-registrations.read");
        using var reader = await catalogue.SignInOperatorAsync(fixture.Trial.CatalogueManagerSeed!);
        string[] names = ["My_Shop Traders", "MyXShop Traders", "50% Supplies", "50X Supplies",
            "Back\\Slash Traders", "BackSlash Traders", "Café_Books", "CaféXBooks"];
        foreach (var name in names)
        {
            await CreateShopAsync(merchant, name);
            await using var scope = fixture.Hosts.Merchant.Services.CreateAsyncScope();
            Assert.True(await scope.ServiceProvider.GetRequiredService<ShopRegistrationDelivery>()
                .DeliverOneAsync(CancellationToken.None));
        }

        foreach (var (filter, expected) in new[]
        {
            ("my_shop", "My_Shop Traders"), ("50%", "50% Supplies"),
            ("back\\", "Back\\Slash Traders"), ("cafe\u0301_", "Café_Books")
        })
        {
            using var response = await reader.SendAsync(
                HttpMethod.Post,
                "/api/admin/lookups/registered-shops",
                new { query = filter },
                await CatalogueAdminFixture.ProofAsync(reader));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            var row = Assert.Single(result.GetProperty("items").EnumerateArray());
            Assert.Equal(expected, row.GetProperty("name").GetString());
        }
    }

    private Task<EntitlementDeliveryFixture> CreateSut() =>
        EntitlementDeliveryFixture.StartAsync(database, merchantServices: _ => { });

    private static async Task CreateShopAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync("/api/shops", new
        {
            name,
            address = "Test road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001"
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var scope = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", scope.GetProperty("accessToken").GetString());
    }
}
