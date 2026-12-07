using System.Net;
using System.Text.Json;
using Npgsql;

namespace Intelibill.Integration.Tests;

[Collection(IntegrationTestGroup.Name)]
public sealed partial class Gstr3bAdjustmentApiTests(PostgreSqlTestFixture fixture)
    : BusinessPostingPeriodTestBase(fixture)
{
    private const string Route = "/api/gst-returns/gstr3b";
    private const string October = "2026-10";
    private const string Adjustments = Route + "/" + October + "/adjustments";

    [Fact]
    public async Task RecordAndReverse_ReplayExactReceiptAndRejectAnotherPayloadOrTenant()
    {
        using var shop = await OpenShopAsync();
        using var otherShop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 5, 8, 0));
        var operationId = Guid.NewGuid();
        var adjustment = await PostAsync(shop, Adjustments, Adjustment(operationId));
        var id = adjustment.GetProperty("id").GetGuid();
        Assert.Equal("R4B1", adjustment.GetProperty("row").GetString());
        Assert.Equal(9m, adjustment.GetProperty("amounts").GetProperty("cgst").GetDecimal());

        var replay = await PostAsync(shop, Adjustments, Adjustment(operationId, cgst: 9.00m));
        Assert.Equal(id, replay.GetProperty("id").GetGuid());
        await ExpectErrorAsync(shop, Adjustments, Adjustment(operationId, cgst: 10m),
            HttpStatusCode.Conflict, "Operation.PayloadMismatch");

        var reverseRoute = $"{Route}/adjustments/{id}/reverse";
        var undo = new { operationId = Guid.NewGuid(), reason = "Corrected review evidence" };
        await ExpectErrorAsync(otherShop, reverseRoute, undo, HttpStatusCode.NotFound, "Gstr3b.AdjustmentNotFound");
        var reversal = await PostAsync(shop, reverseRoute, undo);
        Assert.Equal(id, reversal.GetProperty("reversesAdjustmentId").GetGuid());
        var reversalId = reversal.GetProperty("id").GetGuid();
        var replayedReversal = await PostAsync(shop, reverseRoute, undo);
        Assert.Equal(reversalId, replayedReversal.GetProperty("id").GetGuid());

        var repeat = new { operationId = Guid.NewGuid(), reason = "Second reversal" };
        await ExpectErrorAsync(shop, reverseRoute, repeat, HttpStatusCode.Conflict, "Gstr3b.AdjustmentAlreadyReversed");
        await ExpectErrorAsync(shop, $"{Route}/adjustments/{reversalId}/reverse", repeat,
            HttpStatusCode.Conflict, "Gstr3b.AdjustmentIsReversal");

        using var worksheet = await GetJsonAsync(shop, $"{Route}?period={October}");
        var current = worksheet.RootElement.GetProperty("current");
        Assert.Equal(2, current.GetProperty("adjustments").GetArrayLength());
        var row = Assert.Single(current.GetProperty("rows").EnumerateArray(), item => item.GetProperty("code").GetString() == "R4B1");
        Assert.Equal(0m, row.GetProperty("books").GetProperty("cgst").GetDecimal());
    }

    [Fact]
    public async Task PreparedSnapshotStaysFrozen_AChangedAdjustmentRequiresReprepareAndFiledAdjustmentsAreLocked()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 5, 8, 0));
        var original = await PostAsync(shop, Adjustments, Adjustment(Guid.NewGuid()));
        var originalId = original.GetProperty("id").GetGuid();
        using var initial = await GetJsonAsync(shop, $"{Route}?period={October}");
        var initialHash = CurrentHash(initial);
        await PostAsync(shop, $"{Route}/{October}/prepare", new { expectedHash = initialHash, operationKey = Guid.NewGuid() });

        await PostAsync(shop, Adjustments, Adjustment(Guid.NewGuid(), cgst: 15m));
        using var changed = await GetJsonAsync(shop, $"{Route}?period={October}");
        Assert.Equal("Prepared", changed.RootElement.GetProperty("status").GetString());
        var snapshot = changed.RootElement.GetProperty("prepared");
        Assert.Equal(initialHash, snapshot.GetProperty("figuresHash").GetString());
        Assert.Equal(1, snapshot.GetProperty("adjustments").GetArrayLength());
        var changedHash = CurrentHash(changed);
        Assert.NotEqual(initialHash, changedHash);
        await ExpectErrorAsync(shop, $"{Route}/{October}/file", FileRequest(initialHash),
            HttpStatusCode.Conflict, "GstReturn.FiguresChanged");

        await PostAsync(shop, $"{Route}/{October}/prepare", new { expectedHash = changedHash, operationKey = Guid.NewGuid() });
        await PostAsync(shop, $"{Route}/{October}/file", FileRequest(changedHash));
        await ExpectErrorAsync(shop, Adjustments, Adjustment(Guid.NewGuid()), HttpStatusCode.Conflict, "GstReturn.AlreadyFiled");
        var undo = new { operationId = Guid.NewGuid(), reason = "Refuse after filing" };
        await ExpectErrorAsync(shop, $"{Route}/adjustments/{originalId}/reverse", undo,
            HttpStatusCode.Conflict, "GstReturn.AlreadyFiled");
    }

    [Fact]
    public async Task RoutesDistinguishCalendarQuartersFromMonthsAndStreamTheRequestedFormats()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 7, 1, 8, 0));
        await ExpectErrorAsync(shop, $"{Route}?period=2026-Q3", null,
            HttpStatusCode.BadRequest, "Gstr3b.PeriodNotForFrequency");

        await PostProfileAsync(shop);
        Clock.Set(Utc(2026, 10, 5, 8, 0));
        await ExpectErrorAsync(shop, $"{Route}?period=2026-07", null,
            HttpStatusCode.BadRequest, "Gstr3b.PeriodNotForFrequency");
        using var quarter = await GetJsonAsync(shop, $"{Route}?period=2026-Q3");
        Assert.Equal("2026-07-01", quarter.RootElement.GetProperty("periodStart").GetString());
        Assert.Equal("2026-09-30", quarter.RootElement.GetProperty("periodEnd").GetString());

        using var xlsx = await SendAsync(shop, HttpMethod.Get, $"{Route}/export?period=2026-Q3&format=xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType?.MediaType);
        Assert.Equal(CurrentHash(quarter), Assert.Single(xlsx.Headers.GetValues("X-Gst-Figures-Hash")));
        using var pdf = await SendAsync(shop, HttpMethod.Get, $"{Route}/export?period=2026-Q3&format=pdf&view=current");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task AdjustmentEvidence_IsInvisibleOutsideItsShopAndRejectsUpdateAndDelete()
    {
        using var shop = await OpenShopAsync();
        using var otherShop = await OpenShopAsync();
        Clock.Set(Utc(2026, 11, 5, 8, 0));
        var adjustment = await PostAsync(shop, Adjustments, Adjustment(Guid.NewGuid()));
        var id = adjustment.GetProperty("id").GetGuid();

        await using var connection = new NpgsqlConnection(_factory.RuntimeConnectionString);
        await connection.OpenAsync();
        await SetTenantAsync(connection, otherShop.ShopId);
        await using var count = new NpgsqlCommand("select count(*) from gstr3b_adjustments where id = @id", connection);
        count.Parameters.AddWithValue("id", id);
        Assert.Equal(0L, await count.ExecuteScalarAsync());

        await SetTenantAsync(connection, shop.ShopId);
        Assert.Equal(1L, await count.ExecuteScalarAsync());
        foreach (var statement in new[]
        {
            "update gstr3b_adjustments set reason = 'edited' where id = @id",
            "delete from gstr3b_adjustments where id = @id",
        })
        {
            await using var mutation = new NpgsqlCommand(statement, connection);
            mutation.Parameters.AddWithValue("id", id);
            var rejection = await Assert.ThrowsAsync<PostgresException>(() => mutation.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.CheckViolation, rejection.SqlState);
        }
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, Guid shopId)
    {
        await using var context = new NpgsqlCommand("select set_config('app.active_shop_id', @shop, false)", connection);
        context.Parameters.AddWithValue("shop", shopId.ToString("D"));
        await context.ExecuteNonQueryAsync();
    }

    private static string CurrentHash(JsonDocument response) =>
        response.RootElement.GetProperty("current").GetProperty("figuresHash").GetString()!;

    private static object Adjustment(Guid operationId, decimal cgst = 9m) =>
        new { operationId, row = "R4B1", basis = "Rule42", igst = 0m, cgst, sgst = 9m, cess = 0m, reason = "Reviewed allocation" };

    private static object FileRequest(string expectedHash) =>
        new { expectedHash, operationKey = Guid.NewGuid(), arn = "AA291026123456A", filedOn = "2026-11-04" };

    private static async Task PostProfileAsync(Shop shop)
    {
        var request = new
        {
            effectiveFrom = "2026-07-01",
            filingFrequency = "Quarterly",
            turnoverBand = "UpToFiveCrore",
            expectedRevision = 0,
            reason = "QRMP declaration",
        };
        using var response = await SendAsync(shop, HttpMethod.Put, $"/api/shops/{shop.ShopId}/gst-filing-profile", request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> PostAsync(Shop shop, string path, object payload)
    {
        using var response = await SendAsync(shop, HttpMethod.Post, path, payload);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, json);
        using var body = JsonDocument.Parse(json);
        return body.RootElement.Clone();
    }

    private static async Task ExpectErrorAsync(Shop shop, string path, object? payload, HttpStatusCode status, string code)
    {
        using var response = await SendAsync(shop, payload is null ? HttpMethod.Get : HttpMethod.Post, path, payload);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, json);
        using var body = JsonDocument.Parse(json);
        var problem = body.RootElement;
        var actualCode = problem.TryGetProperty("code", out var extension) ? extension : problem.GetProperty("title");
        Assert.True(code == actualCode.GetString(), json);
    }
}
