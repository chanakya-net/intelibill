using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class TallyExportTrackingTests(PostgreSqlTestFixture fixture) : IAsyncLifetime, IDisposable
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);

    public ValueTask InitializeAsync() => _factory.InitializeAsync();
    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public void Dispose()
    {
        _factory.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task TrackedExport_DiffsMastersAndRedownloadsOriginalFileWithinShop()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-tracking");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);

        using var first = await ExportAsync(client);
        Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
        var masters = first.Headers.GetValues("X-Tally-Master-Count").Single();
        Assert.True(int.Parse(masters, System.Globalization.CultureInfo.InvariantCulture) > 0);
        var firstId = first.Headers.GetValues("X-Tally-Batch-Id").Single();
        var firstFile = await first.Content.ReadAsByteArrayAsync();

        using var second = await ExportAsync(client);
        Assert.True(second.IsSuccessStatusCode, await second.Content.ReadAsStringAsync());
        Assert.Equal("0", second.Headers.GetValues("X-Tally-Master-Count").Single());
        Assert.Equal("0", second.Headers.GetValues("X-Tally-Voucher-Count").Single());

        using var download = await client.GetAsync($"/api/exports/tally/batches/{firstId}/file");
        Assert.Equal(firstFile, await download.Content.ReadAsByteArrayAsync());

        using var history = await client.GetAsync("/api/exports/tally/batches?pageSize=1");
        history.EnsureSuccessStatusCode();
        var page = await history.Content.ReadFromJsonAsync<JsonElement>();
        var cursor = page.GetProperty("nextCursor").GetString();
        Assert.NotNull(cursor);
        using var next = await client.GetAsync($"/api/exports/tally/batches?pageSize=1&cursor={cursor}");
        next.EnsureSuccessStatusCode();
        var nextPage = await next.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(firstId, nextPage.GetProperty("items")[0].GetProperty("id").GetString());

        using var outsider = CreateClient();
        var (_, outsideToken) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(outsider, "tally-outsider");
        outsider.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", outsideToken);
        using var forbidden = await outsider.GetAsync($"/api/exports/tally/batches/{firstId}/file");
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
    }

    [Fact]
    public async Task ProfileAndMappings_ShareVersionAndRejectTheRetiredSalesFormat()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-settings");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);

        var mappings = new[] { new { role = "Sales", qualifier = "", ledgerName = "Mapped Sales", parentGroup = "Sales Accounts" } };
        var url = $"/api/shops/{shopId}/tally-profile/ledger-mappings";
        using var mapped = await client.PutAsJsonAsync(url, new { version = 1, mappings });
        Assert.Equal(HttpStatusCode.OK, mapped.StatusCode);
        using var stale = await client.PutAsJsonAsync(url, new { version = 1, mappings });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var alias = await client.GetAsync("/api/exports/sales?format=tallyXml");
        Assert.Equal(HttpStatusCode.BadRequest, alias.StatusCode);
        Assert.Contains("Export.UnsupportedFormat", await alias.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TrackedExport_AltersMappedExpenseAndCancelsItsOriginalOnceAfterCorrection()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-voucher-actions");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);

        using var created = await client.PostAsJsonAsync("/api/expenses", Expense(118m));
        created.EnsureSuccessStatusCode();
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var first = await ExportAsync(client);
        Assert.Equal("Create", (await FindVoucherAsync(first, id)).Attribute("ACTION")?.Value);

        var mappings = new[] { new { role = "Cash", qualifier = "", ledgerName = "Shop Cash", parentGroup = "Cash-in-Hand" } };
        using var mapped = await client.PutAsJsonAsync($"/api/shops/{shopId}/tally-profile/ledger-mappings", new { version = 1, mappings });
        mapped.EnsureSuccessStatusCode();
        using var remapped = await ExportAsync(client);
        var changed = await FindVoucherAsync(remapped, id);
        Assert.Equal("Alter", changed.Attribute("ACTION")?.Value);
        Assert.Contains(changed.Descendants("LEDGERNAME"), ledger => ledger.Value == "Shop Cash");

        using var corrected = await client.PostAsJsonAsync($"/api/expenses/{id}/correct", Expense(125m));
        corrected.EnsureSuccessStatusCode();
        var replacement = (await corrected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var delta = await ExportAsync(client);
        Assert.Equal("Cancel", (await FindVoucherAsync(delta, id)).Attribute("ACTION")?.Value);
        Assert.Equal("Create", (await FindVoucherAsync(delta, replacement)).Attribute("ACTION")?.Value);
        Assert.Equal("1", delta.Headers.GetValues("X-Tally-Cancel-Count").Single());

        using var unchanged = await ExportAsync(client);
        Assert.Equal("0", unchanged.Headers.GetValues("X-Tally-Cancel-Count").Single());
        Assert.Equal("0", unchanged.Headers.GetValues("X-Tally-Voucher-Count").Single());
    }

    [Fact]
    public async Task TrackedExport_ReturnsConflictWhileAnotherTransactionOwnsTheProfileLock()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-lock");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);

        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("select id from shops where id = @shop for update", connection, transaction);
        command.Parameters.AddWithValue("shop", shopId);
        Assert.Equal(shopId, await command.ExecuteScalarAsync());

        using var denied = await ExportAsync(client);
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        Assert.Contains("TallyExport.ConcurrentExport", await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var history = await client.GetAsync("/api/exports/tally/batches");
        history.EnsureSuccessStatusCode();
        var page = await history.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, page.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task MappedDuties_KeepTheirNativeGroupInMastersAndCombinedExports()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-duty-parent");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);

        var mappings = new[] { new { role = "OutputTax", qualifier = "Cgst:9", ledgerName = "CGST 9", parentGroup = "Output Duties" } };
        using var mapped = await client.PutAsJsonAsync($"/api/shops/{shopId}/tally-profile/ledger-mappings", new { version = 1, mappings });
        mapped.EnsureSuccessStatusCode();
        var today = BusinessDates.Today;
        var baseUrl = $"/api/exports/tally?from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}&scope=";
        using var masters = await client.GetAsync(baseUrl + "Masters");
        masters.EnsureSuccessStatusCode();
        var standalone = System.Xml.Linq.XDocument.Parse(await masters.Content.ReadAsStringAsync());
        using var all = await client.GetAsync(baseUrl + "All");
        all.EnsureSuccessStatusCode();
        var combined = TallyImportXml.ReadPackage(await all.Content.ReadAsByteArrayAsync()).Masters;

        foreach (var document in new[] { standalone, combined })
        {
            var group = Assert.Single(document.Descendants("GROUP"), row => row.Attribute("NAME")?.Value == "Output Duties");
            var ledger = Assert.Single(document.Descendants("LEDGER"), row => row.Attribute("NAME")?.Value == "CGST 9");
            Assert.Equal("Duties & Taxes", group.Element("PARENT")?.Value);
            Assert.Equal("Output Duties", ledger.Element("PARENT")?.Value);
            Assert.Equal("Central Tax", ledger.Element("GSTDUTYHEAD")?.Value);
        }
    }

    [Fact]
    public async Task RetentionSweep_RemovesExpiredFilesFromIdleShopAndRetainsTheHistory()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-idle");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);
        using var old = await ExportAsync(client);
        old.EnsureSuccessStatusCode();
        using var current = await ExportAsync(client);
        current.EnsureSuccessStatusCode();
        var oldId = Guid.Parse(old.Headers.GetValues("X-Tally-Batch-Id").Single());
        var currentId = Guid.Parse(current.Headers.GetValues("X-Tally-Batch-Id").Single());

        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var shopScope = new NpgsqlCommand("select set_config('app.active_shop_id', @shop, false)", connection);
        shopScope.Parameters.AddWithValue("shop", shopId.ToString("D"));
        await shopScope.ExecuteNonQueryAsync();
        await using var ageOld = new NpgsqlCommand(
            "update tally_export_batches set requested_at = current_timestamp - interval '100 days' where id = @id", connection);
        ageOld.Parameters.AddWithValue("id", oldId);
        Assert.Equal(1, await ageOld.ExecuteNonQueryAsync());

        await using var scope = _factory.Services.CreateAsyncScope();
        var sweep = scope.ServiceProvider.GetRequiredService<TallyExportFileRetention>();
        await sweep.PurgeExpiredAsync(DateTimeOffset.UtcNow, CancellationToken.None);

        await using var contents = new NpgsqlCommand(
            "select content is null and storage_key is null from tally_export_batches where id = @id",
            connection);
        contents.Parameters.AddWithValue("id", oldId);
        Assert.Equal(true, await contents.ExecuteScalarAsync());
        contents.Parameters["id"].Value = currentId;
        Assert.Equal(false, await contents.ExecuteScalarAsync());

        await using var storageCheck = new NpgsqlCommand(
            "select storage_key is not null and content is null from tally_export_batches where id = @id",
            connection);
        storageCheck.Parameters.AddWithValue("id", currentId);
        Assert.Equal(true, await storageCheck.ExecuteScalarAsync());

        using var expiredDownload = await client.GetAsync($"/api/exports/tally/batches/{oldId}/file");
        Assert.Equal(HttpStatusCode.NotFound, expiredDownload.StatusCode);

        using var currentDownload = await client.GetAsync($"/api/exports/tally/batches/{currentId}/file");
        Assert.Equal(HttpStatusCode.OK, currentDownload.StatusCode);

        using var history = await client.GetAsync("/api/exports/tally/batches");
        history.EnsureSuccessStatusCode();
        var page = await history.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(page.GetProperty("items").EnumerateArray(), item =>
            item.GetProperty("id").GetGuid() == oldId && !item.GetProperty("canDownload").GetBoolean());
    }

    [Fact]
    public async Task LegacyBatchDownload_FallsBackToStoredBytesWhenStorageKeyIsNull()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-legacy-bytes");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);

        using var created = await ExportAsync(client);
        created.EnsureSuccessStatusCode();
        var batchId = Guid.Parse(created.Headers.GetValues("X-Tally-Batch-Id").Single());
        var expectedBytes = await created.Content.ReadAsByteArrayAsync();
        var compressed = TallyExportTracking.Compress(expectedBytes);

        await using var connection = new NpgsqlConnection(_factory.MigratorConnectionString);
        await connection.OpenAsync();
        await using var shopScope = new NpgsqlCommand("select set_config('app.active_shop_id', @shop, false)", connection);
        shopScope.Parameters.AddWithValue("shop", shopId.ToString("D"));
        await shopScope.ExecuteNonQueryAsync();
        await using var convertLegacy = new NpgsqlCommand(
            "update tally_export_batches set storage_key = null, content = @bytes where id = @id",
            connection);
        convertLegacy.Parameters.AddWithValue("bytes", compressed);
        convertLegacy.Parameters.AddWithValue("id", batchId);
        Assert.Equal(1, await convertLegacy.ExecuteNonQueryAsync());

        using var download = await client.GetAsync($"/api/exports/tally/batches/{batchId}/file");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(expectedBytes, await download.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task OpeningBalances_RecordABatchOnPostAndRefuseGet()
    {
        using var client = CreateClient();
        var (shopId, token) = await TenantRowLevelSecurityTests.CreateShopWithTokenAsync(client, "tally-opening");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await SetProfileAsync(client, shopId);
        var url = FormattableString.Invariant($"/api/exports/tally/opening-balances?asOf={BusinessDates.Today:yyyy-MM-dd}");

        using var read = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, read.StatusCode);

        using var export = await client.PostAsync(url, content: null);
        Assert.True(export.IsSuccessStatusCode, await export.Content.ReadAsStringAsync());
        var batchId = export.Headers.GetValues("X-Tally-Batch-Id").Single();
        using var download = await client.GetAsync($"/api/exports/tally/batches/{batchId}/file");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
    }

    private static object Expense(decimal amount) => new
    {
        categoryName = "Rent",
        amount,
        paidTo = "Tally QA",
        description = "Rent for voucher action test",
        expenseDate = BusinessDates.Today,
    };

    private static async Task<System.Xml.Linq.XElement> FindVoucherAsync(HttpResponseMessage response, Guid remoteId)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var package = TallyImportXml.ReadPackage(await response.Content.ReadAsByteArrayAsync());
        return Assert.Single(package.Vouchers.Descendants("VOUCHER"), row => row.Attribute("REMOTEID")?.Value == remoteId.ToString("D"));
    }

    private HttpClient CreateClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
    });

    private static async Task SetProfileAsync(HttpClient client, Guid shopId)
    {
        using var profile = await client.PutAsJsonAsync(
            $"/api/shops/{shopId}/tally-profile",
            new
            {
                companyName = "Tally QA",
                invoiceMode = "AccountsOnly",
                walkInHandling = "CashLedger",
                salesLedgerMode = "Single",
                defaultGodownName = "Main Location",
                voucherTypeNames = new Dictionary<string, string>(),
                version = 0,
            });
        Assert.True(profile.IsSuccessStatusCode, await profile.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> ExportAsync(HttpClient client)
    {
        var today = BusinessDates.Today;
        return client.PostAsJsonAsync("/api/exports/tally/batches", new { from = today, to = today, scope = "All", mode = "OnlyNew" });
    }
}
