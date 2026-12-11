using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Intelibill.Integration.Tests.Features.Hsn.HsnLookupTestApi;

namespace Intelibill.Integration.Tests.Features.Hsn;

[Collection("Integration Tests")]
public sealed class PartyGstLookupTests : IAsyncLifetime, IDisposable
{
    private const string LookupRoute = "/api/parties/gst-lookup";
    private const string CustomersRoute = "/api/customers";
    private const string SuppliersRoute = "/api/suppliers";
    private const string Gstin = "29ABCDE1234F1ZW";
    private const string AlternateGstin = "29ABCDE1234F2ZV";
    private const string ReviewedName = "Reviewed stationery name";
    private const string ReviewedAddress = "Reviewed stationery address";
    private const string Phone = "+919876543210";
    private const string FinderJson = """
        {
          "success":true, "data":{
            "gstin":"29ABCDE1234F1ZW", "legalName":"Example Stationery Private Limited", "tradeName":"Example Stationery",
            "status":"Active", "taxpayerType":"Composition", "eInvoiceEnabled":false, "provider":"IndiaCos", "isTestData":false,
            "address":{"full":"Provider address","city":"Bengaluru","district":"Bengaluru Urban","state":"Karnataka",
                       "stateCode":"29","pincode":"560004"},
            "sourceDetails":{"return_filings":[{"form":"GSTR3B"}], "pan":"ABCDE1234F"}
          }, "error":null
        }
        """;

    private readonly FakeHsnServiceState _upstream = new() { Responder = _ => FakeHsnServiceState.JsonOk(FinderJson) };
    private readonly ApiWebApplicationFactory _factory;

    public PartyGstLookupTests(PostgreSqlTestFixture fixture)
    {
        _factory = new ApiWebApplicationFactory(fixture, services =>
        {
            services.AddSingleton(_upstream);
            services.AddHttpClient("ShopGstLookup")
                .ConfigurePrimaryHttpMessageHandler(sp => new FakeHsnHttpMessageHandler(sp.GetRequiredService<FakeHsnServiceState>()));
        });
    }

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task CreateCustomer_WithSupplierOption_SavesReviewedPartiesAndOriginalLookup()
    {
        using var client = CreateClient(_factory);
        var (token, shopId) = await CreateOwnerAsync(client);
        var lookupId = await LookupIdAsync(client, token, "customer");
        await AssertNoSnapshotAsync(shopId);

        var customer = await CreatePartyAsync(client, token, CustomersRoute, CustomerRequest(lookupId, alsoAddAsSupplier: true));
        var supplier = await GetOnlyPartyAsync(client, token, SuppliersRoute + "?include_system=false");

        AssertReviewedDetails(customer);
        AssertReviewedDetails(supplier);
        Assert.Equal(Phone, supplier.GetProperty("contactPersonPhone").GetString());
        Assert.Equal("Mysuru", supplier.GetProperty("city").GetString());
        Assert.Equal("570001", supplier.GetProperty("pin").GetString());
        Assert.Equal("Composition", supplier.GetProperty("registrationType").GetString());
        Assert.Equal("ABCDE1234F", supplier.GetProperty("pan").GetString());
        Assert.Equal("Example Stationery Private Limited", supplier.GetProperty("legalName").GetString());
        await AssertOriginalSnapshotAsync(shopId, lookupId, customer.GetProperty("customerId").GetGuid(), null);
        Assert.Equal(1, _upstream.CallCount);
    }

    [Fact]
    public async Task CreateSupplier_WithCustomerOption_SavesBothAndStartsCustomerWithoutCredit()
    {
        using var client = CreateClient(_factory);
        var (token, shopId) = await CreateOwnerAsync(client);
        var lookupId = await LookupIdAsync(client, token, "supplier");

        var supplier = await CreatePartyAsync(client, token, SuppliersRoute, SupplierRequest(lookupId, alsoAddAsCustomer: true));
        var customer = await GetOnlyPartyAsync(client, token, CustomersRoute);

        AssertReviewedDetails(supplier);
        AssertReviewedDetails(customer);
        Assert.Equal(Phone, customer.GetProperty("phoneNumber").GetString());
        Assert.Equal("Composition", customer.GetProperty("effectiveRegistrationType").GetString());
        Assert.Equal(0m, customer.GetProperty("creditLimit").GetDecimal());
        Assert.Equal("NoCredit", customer.GetProperty("creditPolicyMode").GetString());
        Assert.Equal(JsonValueKind.Null, customer.GetProperty("creditTermsDays").ValueKind);
        await AssertOriginalSnapshotAsync(shopId, lookupId, null, supplier.GetProperty("supplierId").GetGuid());
        Assert.Equal(1, _upstream.CallCount);
    }

    [Theory]
    [InlineData(CustomersRoute)]
    [InlineData(SuppliersRoute)]
    public async Task CreateParty_WithoutGstRegistration_CanAddCounterpartManually(string route)
    {
        using var client = CreateClient(_factory);
        var (token, shopId) = await CreateOwnerAsync(client);
        var request = route == CustomersRoute
            ? CustomerRequest(alsoAddAsSupplier: true, gstin: null)
            : SupplierRequest(alsoAddAsCustomer: true, gstin: null);
        await CreatePartyAsync(client, token, route, request);

        var customer = await GetOnlyPartyAsync(client, token, CustomersRoute);
        var supplier = await GetOnlyPartyAsync(client, token, SuppliersRoute + "?include_system=false");
        Assert.Equal("Unregistered", customer.GetProperty("effectiveRegistrationType").GetString());
        Assert.Equal("Unregistered", supplier.GetProperty("registrationType").GetString());
        Assert.Equal(Phone, customer.GetProperty("phoneNumber").GetString());
        Assert.Equal(Phone, supplier.GetProperty("contactPersonPhone").GetString());
        await AssertNoSnapshotAsync(shopId);
        Assert.Equal(0, _upstream.CallCount);
    }

    [Fact]
    public async Task CreateCustomer_RejectsASecondSaveUsingTheSameLookup()
    {
        using var client = CreateClient(_factory);
        var (token, shopId) = await CreateOwnerAsync(client);
        var lookupId = await LookupIdAsync(client, token, "customer");
        var customer = await CreatePartyAsync(client, token, CustomersRoute, CustomerRequest(lookupId));

        using var request = AuthedPost(CustomersRoute, token, CustomerRequest(lookupId));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Shop.GstLookupExpired", await response.Content.ReadAsStringAsync());
        await GetOnlyPartyAsync(client, token, CustomersRoute);
        await AssertOriginalSnapshotAsync(shopId, lookupId, customer.GetProperty("customerId").GetGuid(), null);
    }

    [Fact]
    public async Task Lookup_WhenPending_ReturnsTheRetryDelay()
    {
        _upstream.Responder = _ => new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(45)) }
        };
        using var client = CreateClient(_factory);
        var (token, shopId) = await CreateOwnerAsync(client);

        using var request = AuthedPost(LookupRoute, token, new { gstin = Gstin, partyType = "supplier" });
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(45), response.Headers.RetryAfter?.Delta);
        Assert.Equal(45, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retryAfterSeconds").GetInt32());
        await AssertNoSnapshotAsync(shopId);
    }

    [Fact]
    public async Task CreateCustomer_WhenSupplierGstinIsAlreadyUsed_SavesNeitherCustomerNorLookup()
    {
        using var client = CreateClient(_factory);
        var (token, shopId) = await CreateOwnerAsync(client);
        await CreatePartyAsync(client, token, SuppliersRoute, SupplierRequest());
        var lookupId = await LookupIdAsync(client, token, "customer");

        using var request = AuthedPost(CustomersRoute, token, CustomerRequest(lookupId, alsoAddAsSupplier: true));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Supplier.GstinAlreadyUsed", await response.Content.ReadAsStringAsync());
        Assert.Empty((await GetPartiesAsync(client, token, CustomersRoute)).EnumerateArray());
        await AssertNoSnapshotAsync(shopId);
    }

    [Fact]
    public async Task CreateSupplier_WithCustomerOptionAndNoPhone_SavesNeitherParty()
    {
        using var client = CreateClient(_factory);
        var (token, _) = await CreateOwnerAsync(client);

        using var request = AuthedPost(SuppliersRoute, token, SupplierRequest(alsoAddAsCustomer: true, phone: null));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await GetPartiesAsync(client, token, SuppliersRoute + "?include_system=false")).EnumerateArray());
        Assert.Empty((await GetPartiesAsync(client, token, CustomersRoute)).EnumerateArray());
    }

    [Theory]
    [InlineData("customer", AlternateGstin)]
    [InlineData("supplier", Gstin)]
    public async Task CreateCustomer_RejectsLookupForDifferentRegistrationOrPartyKind(string lookupPartyType, string reviewedGstin)
    {
        using var client = CreateClient(_factory);
        var (token, shopId) = await CreateOwnerAsync(client);
        var lookupId = await LookupIdAsync(client, token, lookupPartyType);

        using var request = AuthedPost(CustomersRoute, token, CustomerRequest(lookupId, gstin: reviewedGstin));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Shop.GstLookupExpired", await response.Content.ReadAsStringAsync());
        Assert.Empty((await GetPartiesAsync(client, token, CustomersRoute)).EnumerateArray());
        await AssertNoSnapshotAsync(shopId);
    }

    [Fact]
    public async Task CreateCustomer_RejectsLookupFromAnotherMerchantSession()
    {
        using var client = CreateClient(_factory);
        var (owner, _) = await CreateOwnerAsync(client);
        var (other, otherShopId) = await CreateOwnerAsync(client);
        var lookupId = await LookupIdAsync(client, owner, "customer");

        using var request = AuthedPost(CustomersRoute, other, CustomerRequest(lookupId));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Shop.GstLookupExpired", await response.Content.ReadAsStringAsync());
        await AssertNoSnapshotAsync(otherShopId);
    }

    [Fact]
    public async Task Staff_CanCreateCustomerButCannotLookUpOrAddSupplier()
    {
        using var client = CreateClient(_factory);
        var (owner, shopId) = await CreateOwnerAsync(client);
        var staff = await CreateStaffAsync(client, owner, shopId);

        using var lookup = AuthedPost(LookupRoute, staff, new { gstin = Gstin, partyType = "supplier" });
        using var lookupResponse = await client.SendAsync(lookup);
        Assert.Equal(HttpStatusCode.Forbidden, lookupResponse.StatusCode);
        Assert.Equal(0, _upstream.CallCount);

        using var add = AuthedPost(CustomersRoute, staff, CustomerRequest(alsoAddAsSupplier: true));
        using var addResponse = await client.SendAsync(add);
        Assert.Equal(HttpStatusCode.Forbidden, addResponse.StatusCode);
        Assert.Empty((await GetPartiesAsync(client, owner, CustomersRoute)).EnumerateArray());
        Assert.Empty((await GetPartiesAsync(client, owner, SuppliersRoute + "?include_system=false")).EnumerateArray());

        var lookupId = await LookupIdAsync(client, staff, "customer");
        var customer = await CreatePartyAsync(client, staff, CustomersRoute, CustomerRequest(lookupId));
        await AssertOriginalSnapshotAsync(shopId, lookupId, customer.GetProperty("customerId").GetGuid(), null);
        Assert.Equal(1, _upstream.CallCount);
    }

    private async Task AssertNoSnapshotAsync(Guid shopId)
    {
        await using var db = new NpgsqlConnection(_factory.MigratorConnectionString);
        await db.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT count(*) FROM party_gst_lookup_snapshots WHERE shop_id = @shop", db);
        query.Parameters.AddWithValue("shop", shopId);
        Assert.Equal(0L, await query.ExecuteScalarAsync());
    }

    private async Task AssertOriginalSnapshotAsync(Guid shopId, Guid lookupId, Guid? customerId, Guid? supplierId)
    {
        await using var db = new NpgsqlConnection(_factory.MigratorConnectionString);
        await db.OpenAsync();
        await using var query = new NpgsqlCommand("""
            SELECT id, customer_id, supplier_id, gstin, provider, response_json::text
            FROM party_gst_lookup_snapshots WHERE shop_id = @shop
            """, db);
        query.Parameters.AddWithValue("shop", shopId);
        await using var row = await query.ExecuteReaderAsync();
        Assert.True(await row.ReadAsync());
        Assert.Equal(lookupId, row.GetGuid(0));
        Assert.Equal(customerId, row.IsDBNull(1) ? (Guid?)null : row.GetGuid(1));
        Assert.Equal(supplierId, row.IsDBNull(2) ? (Guid?)null : row.GetGuid(2));
        Assert.Equal(Gstin, row.GetString(3));
        Assert.Equal("IndiaCos", row.GetString(4));
        using var expected = JsonDocument.Parse(FinderJson);
        using var stored = JsonDocument.Parse(row.GetString(5));
        Assert.True(JsonElement.DeepEquals(expected.RootElement, stored.RootElement));
        Assert.False(await row.ReadAsync());
    }

    private static void AssertReviewedDetails(JsonElement party)
    {
        Assert.Equal(ReviewedName, party.GetProperty("name").GetString());
        Assert.Equal(ReviewedAddress, party.GetProperty("address").GetString());
        Assert.Equal(Gstin, party.GetProperty("gstin").GetString());
        Assert.Equal("29", party.GetProperty("stateCode").GetString());
    }

    private static async Task<Guid> LookupIdAsync(HttpClient client, string token, string partyType)
    {
        using var request = AuthedPost(LookupRoute, token, new { gstin = Gstin.ToLowerInvariant(), partyType });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Gstin, preview.GetProperty("gstin").GetString());
        Assert.Equal("Provider address", preview.GetProperty("address").GetProperty("full").GetString());
        Assert.False(preview.TryGetProperty("sourceDetails", out _));
        var lookupId = preview.GetProperty("lookupId").GetGuid();
        Assert.NotEqual(Guid.Empty, lookupId);
        return lookupId;
    }

    private static async Task<(string Token, Guid ShopId)> CreateOwnerAsync(HttpClient client)
    {
        var unscopedToken = await RegisterAsync(client);
        using var request = AuthedPost("/api/shops", unscopedToken, new
        {
            name = $"Party test shop {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001"
        });
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var shop = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (shop.GetProperty("accessToken").GetString()!, shop.GetProperty("activeShopId").GetGuid());
    }

    private static async Task<string> CreateStaffAsync(HttpClient client, string ownerToken, Guid shopId)
    {
        var email = $"party-test-staff-{Guid.NewGuid():N}@test.com";
        const string password = "Pass123!Aa";
        using var seed = AuthedPost("/api/users", ownerToken, new
        {
            email,
            password,
            confirmPassword = password,
            firstName = "Test",
            lastName = "Staff",
            phoneNumber = "+919876543211",
            role = "Staff",
            shopIds = new[] { shopId }
        });
        using var seeded = await client.SeedVerifiedStaffAsync(seed);
        seeded.EnsureSuccessStatusCode();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { identifier = email, password });
        login.EnsureSuccessStatusCode();
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    private static async Task<JsonElement> CreatePartyAsync(HttpClient client, string token, string route, object body)
    {
        using var request = AuthedPost(route, token, body);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetOnlyPartyAsync(HttpClient client, string token, string route) =>
        Assert.Single((await GetPartiesAsync(client, token, route)).EnumerateArray());

    private static async Task<JsonElement> GetPartiesAsync(HttpClient client, string token, string route)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static object CustomerRequest(Guid? lookupId = null, bool alsoAddAsSupplier = false, string? gstin = Gstin) => new
    {
        name = ReviewedName,
        phoneNumber = Phone,
        address = ReviewedAddress,
        isActive = true,
        creditPolicyMode = "NoCredit",
        gstin,
        stateCode = "29",
        registrationType = gstin is null ? "Unregistered" : "Composition",
        gstLookupId = lookupId,
        alsoAddAsSupplier,
        supplierCity = "Mysuru",
        supplierPin = "570001"
    };

    private static object SupplierRequest(
        Guid? lookupId = null, bool alsoAddAsCustomer = false, string? phone = Phone, string? gstin = Gstin) => new
        {
            name = ReviewedName,
            contactPersonPhone = phone,
            address = ReviewedAddress,
            city = "Mysuru",
            stateCode = "29",
            pin = "570001",
            isActive = true,
            registrationType = gstin is null ? "Unregistered" : "Composition",
            gstin,
            gstLookupId = lookupId,
            alsoAddAsCustomer
        };
}
