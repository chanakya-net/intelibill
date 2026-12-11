using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Licensing.Offline;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Billing;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Licensing;
using Intelibill.Infrastructure.Options;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Intelibill.Shared.Web.Delivery;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Intelibill.Integration.Tests;

public abstract partial class OfflinePermitHttpFixture
{
#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected static async Task<JsonNode> BuildIssuedInvoiceAsync(
        HttpClient client, Actor actor, DateTimeOffset start, DateTimeOffset end, string scenario,
        DateTimeOffset? soldAtOverride = null, string device = Device, Guid? tillSessionId = null)
#pragma warning restore IB1004
    {
        var lease = await ReserveHttpAsync(client, device);
        var grant = RequireLicenceEvidence(lease);
        var stream = await StreamSnapshotHttpAsync(client, BoundStreamUrl(
            lease.GetProperty("leaseId").GetGuid(), grant.GetProperty("grantId").GetGuid(), device, tillSessionId));
        var delivery = stream.RequirePermitImmediatelyBeforeComplete();
        var evidence = JsonSerializer.SerializeToNode(new
        {
            version = 1,
            permitId = delivery.GetProperty("permitId"),
            grantId = grant.GetProperty("grantId"),
            grantSha256 = grant.GetProperty("grantSha256"),
            leaseId = lease.GetProperty("leaseId"),
            snapshotId = stream.Metadata.GetProperty("snapshotId"),
            keyId = delivery.GetProperty("keyId"),
            signedPermit = delivery.GetProperty("signedPermit"),
        })!;
        var soldAt = soldAtOverride ?? scenario switch
        {
            "start" => start,
            "before" => start.AddMicroseconds(-1),
            "deadline" => end,
            _ => end.AddMicroseconds(-1),
        };
        var number = lease.GetProperty("prefix").GetString() +
            lease.GetProperty("rangeStart").GetInt32().ToString("D6", CultureInfo.InvariantCulture);
        var sale = BuildInvoiceJson(number, actor.User, soldAt, stream);
        switch (scenario)
        {
            case "digest":
                evidence["grantSha256"] = new string('0', 64);
                break;
            case "signature":
                evidence["signedPermit"] = "invalid-local-fixture";
                break;
            case "key":
                evidence["keyId"] = "unknown";
                break;
            case "lease":
                evidence["leaseId"] = Guid.NewGuid();
                break;
            case "unsupported":
                evidence["version"] = 2;
                break;
            case "issuer":
                sale["issuedByUserId"] = Guid.NewGuid();
                break;
            case "expiry":
                sale["items"]![0]!["expiryEvidence"]!["policyVersion"] = 77;
                break;
            case "arithmetic":
                sale["items"]![0]!["taxableAmount"] = 100;
                break;
        }
        if (scenario != "missing")
        {
            sale["licenceEvidence"] = scenario == "shape" ? new JsonArray(1) : evidence;
        }

        return sale;
    }

    private protected static JsonNode BuildInvoiceJson(string number, Guid user, DateTimeOffset soldAt, SnapshotStreamResponse stream)
    {
        var batch = stream.Records.Single(x => x.GetProperty("type").GetString() == "batch").GetProperty("batch");
        return JsonSerializer.SerializeToNode(new
        {
            clientSaleId = Guid.NewGuid().ToString("N"),
            invoiceNumber = number,
            soldAt,
            issuedByUserId = user,
            calculationVersion = 1,
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 2,
            subtotalBeforeDiscount = 2,
            totalBeforeDiscount = 2,
            totalAmount = 2,
            items = new[]
            {
                new
                {
                    barcode = batch.GetProperty("barcode"), batchNumber = "LOT", itemName = "Fixture stock", quantity = 1,
                    costPrice = 1, salesPrice = 2, mrp = 2, inventoryBatchId = batch.GetProperty("batchId"),
                    preTaxAmountBeforeDiscount = 2, taxableAmount = 2, totalAmount = 2,
                    expiryEvidence = new
                    {
                        evidenceId = batch.GetProperty("expiryEvidenceId"),
                        catalogVersion = stream.Metadata.GetProperty("catalogVersion"),
                        policyVersion = batch.GetProperty("effectivePolicy").GetProperty("version"),
                        businessDate = soldAt.ToOffset(TimeSpan.FromMinutes(330)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        decisionCode = "Allowed",
                    },
                },
            },
        })!;
    }

    private protected async Task<ShopEconomicFacts> ReadEconomicFactsAsync(Guid shopId)
    {
        await using var db = Open(Migrator);
        return new(
            await db.Sales.CountAsync(x => x.ShopId == shopId, Ct),
            await db.StockTransactions.CountAsync(x => x.ShopId == shopId && x.TransactionType == StockTransactionType.Out, Ct),
            await db.CustomerLedgerEntries.CountAsync(x => x.ShopId == shopId, Ct),
            await db.Set<TillSourceRecord>().CountAsync(x => x.ShopId == shopId, Ct),
            await db.InventoryBatches.Where(x => x.ShopId == shopId).SumAsync(x => x.Quantity, Ct));
    }

    private protected sealed record ShopEconomicFacts(
        int Sales,
        int OutStockTransactions,
        int LedgerEntries,
        int TillRecords,
        decimal BatchQuantity);

    private protected async Task<Guid> OpenTillAsync(ApiWebApplicationFactory host, Actor actor)
    {
        var rollout = host.Services.GetRequiredService<IOptions<TillSessionOptions>>().Value;
        rollout.Enabled = true;
        rollout.AllowedShopIds = [.. rollout.AllowedShopIds, actor.Shop];

        await using var db = Open(Migrator);
        if (await db.Set<ShopTillSetting>().AnyAsync(x => x.ShopId == actor.Shop, Ct))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE shop_till_settings SET enabled = true WHERE shop_id = {actor.Shop}", Ct);
        }
        else
        {
            db.Add(ShopTillSetting.Create(actor.Shop, enabled: true));
        }

        var now = _clock.Now;
        var zone = await db.Shops.Where(x => x.Id == actor.Shop).Select(x => x.BusinessTimeZoneId).SingleAsync(Ct);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
        var till = Till.Create(actor.Shop, $"Front {Guid.NewGuid():N}"[..20], actor.User, now).Value;
        var session = TillSession.Open(
            actor.Shop,
            till.Id,
            actor.User,
            till.Name,
            "Fixture Owner",
            actor.User,
            now,
            date,
            zone,
            0m,
            null).Value;
        db.AddRange(till, session);
        await db.SaveChangesAsync(Ct);
        return session.Id;
    }

    private protected static async Task<JsonElement> ReserveHttpAsync(HttpClient client, string device = Device, int? blockSize = 25)
    {
        using var response = await client.PostAsJsonAsync("/api/sales/invoice-leases/reserve", new { deviceId = device, blockSize }, Ct);
        return await ReadSuccessAsync(response);
    }

    private protected static string BoundStreamUrl(Guid leaseId, Guid grantId, string deviceId, Guid? tillSessionId = null) =>
        $"/api/sales/offline-snapshot/stream?leaseId={leaseId:D}&grantId={grantId:D}&deviceId={Uri.EscapeDataString(deviceId)}" +
        (tillSessionId is { } till ? $"&tillSessionId={till:D}" : string.Empty);

    private protected static async Task<SnapshotStreamResponse> StreamSnapshotHttpAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var records = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonElement.Parse(line)).ToArray();
        return new SnapshotStreamResponse(records);
    }

    private protected static async Task<ErrorOr<OfflineLicensePermitV1>> VerifyAsync(
        ApiWebApplicationFactory host, Actor actor, string? permit, OfflinePermitScope scope, DateTimeOffset at)
    {
        using var ambient = AmbientSessionContext.Enter(actor.User, actor.Shop);
        await using var services = host.Services.CreateAsyncScope();
        return await services.ServiceProvider.GetRequiredService<IOfflineLicencePermitIssuer>().VerifyAsync(permit, scope, at, Ct);
    }

    private protected static OfflinePermitScope ScopeOf(Actor actor, Guid lease, string device = Device) =>
        new(actor.Shop, actor.User, actor.Session, device, lease);

    private protected async Task<Evidence> EvidenceAsync(Guid shop)
    {
        await using var db = Open(Migrator);
        return new(
            await db.Set<OfflineLicenseGrant>().CountAsync(x => x.ShopId == shop, Ct),
            await db.Set<OfflineLicensePermit>().CountAsync(x => x.ShopId == shop, Ct),
            await db.Set<OfflineLicenseVerificationKey>().CountAsync(x => x.ShopId == shop, Ct));
    }

    private protected static string Code<T>(ErrorOr<T> result) => result.IsError ? result.FirstError.Code : "(issued)";

    private protected static T Issued<T>(ErrorOr<T> result)
    {
        Assert.False(result.IsError, result.IsError ? $"{result.FirstError.Code}: {result.FirstError.Description}" : null);
        return result.Value;
    }

    private protected static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(code, (body.TryGetProperty("code", out var stable) ? stable : body.GetProperty("title")).GetString());
        }
    }

    private protected static async Task<JsonElement> ReadSuccessAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {text}");
        return string.IsNullOrWhiteSpace(text) ? default : JsonElement.Parse(text);
    }

    private protected static JsonElement RequireLicenceEvidence(JsonElement lease)
    {
        Assert.True(lease.TryGetProperty("licenceEvidence", out var evidence) && evidence.ValueKind == JsonValueKind.Object,
            $"Reservation response did not include licenceEvidence: {lease}");
        return evidence;
    }

    private protected static ApplicationDbContext Open(string connection) => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseNpgsql(connection).UseSnakeCaseNamingConvention().Options);

    private protected sealed record Actor(Guid User, Guid Shop, Guid Session, string Email, Binding Binding);
    private protected sealed record Binding(Guid Shop, Guid Account, Guid Request, Guid Term);
    private protected sealed record Evidence(int Grants, int Permits, int Keys);

    private protected sealed record SnapshotStreamResponse(JsonElement[] Records)
    {
        public JsonElement Metadata => Records.Single(x => x.GetProperty("type").GetString() == "metadata").GetProperty("metadata");
        public JsonElement Complete => Records.Single(x => x.GetProperty("type").GetString() == "complete").GetProperty("complete");
        public JsonElement[] PermitRecords => Records.Where(x => x.GetProperty("type").GetString() == "licencePermit").ToArray();

        public JsonElement RequirePermitImmediatelyBeforeComplete()
        {
            Assert.True(Records.Length >= 3, $"Expected licencePermit before complete, got {Records.Length} records.");
            Assert.Equal("complete", Records[^1].GetProperty("type").GetString());
            Assert.Equal("licencePermit", Records[^2].GetProperty("type").GetString());
            Assert.Single(PermitRecords);
            return Records[^2].GetProperty("licencePermit");
        }
    }

    private protected sealed record PermitKey(string Id, RSA Rsa)
    {
        public byte[] PublicKey => Rsa.ExportSubjectPublicKeyInfo();
        public string Fingerprint => Convert.ToHexStringLower(SHA256.HashData(PublicKey));
    }

    private protected sealed class PermitKeyOptions(PermitKey? key) : IOptionsMonitor<MerchantBillingDelegationOptions>
    {
        private readonly MerchantBillingDelegationOptions _permit = key is null ? new() : new()
        {
            LocalKeyId = key.Id,
            LocalPrivateKeyPem = key.Rsa.ExportPkcs8PrivateKeyPem(),
        };
        public MerchantBillingDelegationOptions CurrentValue => Get(null);
        public MerchantBillingDelegationOptions Get(string? name) => name == OfflinePermitContractV1.Section ? _permit : new();
        public IDisposable? OnChange(Action<MerchantBillingDelegationOptions, string?> listener) => null;
    }

    private protected sealed class AmbientSessionContext(ICurrentSessionContext request) : ICurrentSessionContext
    {
        private static readonly AsyncLocal<(Guid User, Guid Shop)?> Caller = new();
        public Guid? UserId => Caller.Value?.User ?? request.UserId;
        public Guid? ActiveShopId => Caller.Value?.Shop ?? request.ActiveShopId;
        public static IDisposable Enter(Guid user, Guid shop) { Caller.Value = (user, shop); return new Leave(); }
        private sealed class Leave : IDisposable { public void Dispose() => Caller.Value = null; }
    }

    private protected sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private long _ticks = now.UtcTicks;
        public DateTimeOffset Now
        {
            get => new(
            Interlocked.Read(ref _ticks),
            TimeSpan.Zero); set => Interlocked.Exchange(ref _ticks, value.UtcTicks);
        }
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
