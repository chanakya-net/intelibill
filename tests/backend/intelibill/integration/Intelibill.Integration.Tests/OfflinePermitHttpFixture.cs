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

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
/// <summary>
/// PermitLeaseBinding: HTTP reservation and bound offline-snapshot permit delivery on real PostgreSQL under
/// the restricted runtime role and a fixed clock. Entitlement projections use a synthetic verified
/// assertion applied through the production projection store (HTTP entitlement signature verification
/// is covered by VerifiedTradingAuthorityLicensingTests); grants and permits are signed with locally generated RSA keys.
/// No live licensing provider or Azure Key Vault is contacted.
/// </summary>
public abstract partial class OfflinePermitHttpFixture(PostgreSqlTestFixture fixture, ITestOutputHelper output) : IDisposable
#pragma warning restore CA1506
{
    private protected const string Device = "permit-lease-binding-device";
    private protected const string OwnerPassword = "Pass123!Aa";
    private protected readonly ITestOutputHelper _output = output;
    private protected readonly TestClock _clock = new(EntitlementSnapshotsV1.Instant(TimeProvider.System));
    private protected readonly PermitKey _keyA = new("permit-lease-binding-key-a", RSA.Create(2048));
    private protected Func<string>? _migratorConnection;
    private protected MerchantDatabaseLease? _database;
    private protected PostgreSqlTestFixture Fixture { get; } = fixture;
    private protected string Migrator =>
        _database?.MigratorConnectionString
        ?? (_migratorConnection ?? throw new InvalidOperationException("Host not created."))();
    private protected static CancellationToken Ct => CancellationToken.None;

    public void Dispose() { _keyA.Rsa.Dispose(); GC.SuppressFinalize(this); }

    private protected static DateTimeOffset At(string instant) =>
        DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture);

    private protected ApiWebApplicationFactory CreateHost(
        PermitKey? key = null,
        bool configureSigner = true,
        Action<IServiceCollection>? configure = null,
        string? databaseName = null)
    {
        var host = new ApiWebApplicationFactory(Fixture, services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(_clock);

            var request = services.Last(x => x.ServiceType == typeof(ICurrentSessionContext));
            services.RemoveAll<ICurrentSessionContext>();
            services.AddScoped<ICurrentSessionContext>(provider => new AmbientSessionContext(
                (ICurrentSessionContext)(request.ImplementationFactory?.Invoke(provider)
                    ?? ActivatorUtilities.CreateInstance(provider, request.ImplementationType!))));
            services.AddSingleton<IOptionsMonitor<MerchantBillingDelegationOptions>>(
                new PermitKeyOptions(configureSigner ? key ?? _keyA : null));
            configure?.Invoke(services);
        }, runtimeIdentityOutsideRequests: true, databaseName: databaseName);
        if (databaseName is null)
        {
            _migratorConnection = () => host.MigratorConnectionString;
        }

        return host;
    }

    private protected static HttpClient CreateClient(ApiWebApplicationFactory host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private protected async Task<Actor> OpenShopAsync(
        HttpClient client, DateTimeOffset verified, DateTimeOffset end, bool goods = true,
        Guid? account = null, bool licensed = true)
    {
        _clock.Now = EntitlementSnapshotsV1.Instant(TimeProvider.System);
        var email = $"permit-lease-binding-{Guid.NewGuid():N}@fixture.test";
        using var enroll = await client.EnrollAsync(new { email, password = OwnerPassword, firstName = "Test", lastName = "Owner" });
        client.DefaultRequestHeaders.Authorization = new("Bearer", (await ReadSuccessAsync(enroll)).GetProperty("accessToken").GetString());
        using var created = await client.PostAsJsonAsync("/api/shops", new
        {
            name = "PermitLeaseBinding merchant",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            taxProfile = new { stateCode = "29", taxRegime = "Unregistered", eInvoiceStatus = "BelowThreshold", invoiceSeriesCode = "A" },
        }, Ct);
        var token = (await ReadSuccessAsync(created)).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var jwt = new JwtSecurityToken(token);
        var shop = Guid.Parse(jwt.Claims.Single(x => x.Type == "active_shop_id").Value);
        var user = Guid.Parse(jwt.Claims.Single(x => x.Type == "sub").Value);
        var session = Guid.Parse(jwt.Claims.Single(x => x.Type == "sid").Value);
        if (goods)
        {
            await SeedGoodsAsync(client);
        }

        await PinAuthEndAsync(session, verified.AddDays(400));
        _clock.Now = verified;
        var actor = new Actor(user, shop, session, email, new Binding(shop, Guid.Empty, Guid.Empty, Guid.Empty));
        return licensed ? await LicenseAsync(actor, verified, end, account) : actor;
    }

    private protected async Task<Actor> LicenseAsync(Actor actor, DateTimeOffset verified, DateTimeOffset end, Guid? account = null)
    {
        _clock.Now = verified;
        var binding = await BindAsync(actor.Shop, account);
        await ApplyAsync(binding, end);
        return actor with { Binding = binding };
    }

    private protected async Task<HttpClient> CreateSecondSessionClientAsync(
        ApiWebApplicationFactory host,
        Actor actor,
        DateTimeOffset authUntil)
    {
        var saved = _clock.Now;
        _clock.Now = EntitlementSnapshotsV1.Instant(TimeProvider.System);
        try
        {
#pragma warning disable CA2000 // Keep the transport alive for its consuming client or fixture.
            var client = CreateClient(host);
#pragma warning restore CA2000
            using var login = await client.PostAsJsonAsync(
                "/api/auth/login",
                new { identifier = actor.Email, password = OwnerPassword },
                Ct);
            await SwitchClientShopAsync(
                client,
                (await ReadSuccessAsync(login)).GetProperty("accessToken").GetString()!,
                actor.Shop,
                authUntil);
            return client;
        }
        finally { _clock.Now = saved; }
    }

    private protected async Task<HttpClient> CreateStaffClientAsync(ApiWebApplicationFactory host, Guid shopId, DateTimeOffset authUntil)
    {
        var saved = _clock.Now;
        _clock.Now = EntitlementSnapshotsV1.Instant(TimeProvider.System);
        try
        {
#pragma warning disable CA2000 // Keep the transport alive for its consuming client or fixture.
            var client = CreateClient(host);
#pragma warning restore CA2000
            using var enroll = await client.EnrollAsync(new
            {
                email = $"permit-lease-binding-staff-{Guid.NewGuid():N}@fixture.test",
                password = OwnerPassword,
                firstName = "Shop",
                lastName = "Staff",
            });
            var enrollToken = (await ReadSuccessAsync(enroll)).GetProperty("accessToken").GetString()!;
            var userId = Guid.Parse(new JwtSecurityToken(enrollToken).Claims.Single(x => x.Type == "sub").Value);
            await using (var db = Open(Migrator))
            {
                db.ShopMemberships.Add(ShopMembership.Create(shopId, userId, ShopRole.Staff, false));
                await db.SaveChangesAsync(Ct);
            }
            await SwitchClientShopAsync(client, enrollToken, shopId, authUntil);
            return client;
        }
        finally { _clock.Now = saved; }
    }

    private protected async Task SwitchClientShopAsync(HttpClient client, string initialToken, Guid shopId, DateTimeOffset authUntil)
    {
        client.DefaultRequestHeaders.Authorization = new("Bearer", initialToken);
        using var switched = await client.PostAsJsonAsync("/api/shops/switch", new { shopId }, Ct);
        var token = (await ReadSuccessAsync(switched)).GetProperty("accessToken").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var session = Guid.Parse(new JwtSecurityToken(token).Claims.Single(x => x.Type == "sid").Value);
        await PinAuthEndAsync(session, authUntil);
    }

    private protected static async Task SeedGoodsAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = "Fixture stock",
            barcode = Guid.NewGuid().ToString("N"),
            uom = "pcs",
            batchNumber = "LOT",
            quantity = 10m,
            totalPurchaseCost = 10m,
            mrp = 2m,
            salesPrice = 2m,
            taxRatePercent = 0m,
            taxIncluded = false,
            purchaseTaxIncluded = false,
        }, Ct);
        await ReadSuccessAsync(response);
    }

    private protected async Task PinAuthEndAsync(Guid session, DateTimeOffset sessionEnd, DateTimeOffset? refreshEnd = null)
    {
        await using var db = Open(Migrator);
        await db.Database.ExecuteSqlAsync($"UPDATE auth_sessions SET expires_at = {sessionEnd} WHERE id = {session}", Ct);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE refresh_tokens SET expires_at = {refreshEnd ?? sessionEnd} WHERE auth_session_id = {session}", Ct);
    }

    private protected async Task<Binding> BindAsync(Guid shop, Guid? account = null)
    {
        await using var db = Open(Migrator);
        var membership = await db.ShopMemberships.SingleAsync(x => x.ShopId == shop && x.Role == ShopRole.Owner, Ct);
        var binding = new Binding(shop, account ?? Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var now = _clock.Now;
        foreach (var kind in new[] { "Granted", "Accepted" })
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO public.shop_affiliation_consent_events (id, shop_id, account_id, request_id,
                    actor_id, membership_id, authority_version, operation_key, kind, recorded_at, term_id,
                    shop_name, owner_name, request_expires_at)
                VALUES ({Guid.NewGuid()}, {shop}, {binding.Account}, {binding.Request},
                    {membership.UserId}, {membership.Id}, {membership.AuthorityVersion}, {Guid.NewGuid()}, {kind}, {now},
                    {binding.Term}, {"PermitLeaseBinding merchant"}, {"Fixture Owner"}, {now.AddDays(15)})
                """, Ct);
        }

        return binding;
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private protected async Task ApplyAsync(
        Binding binding, DateTimeOffset end, long revision = 1, string restriction = "Unrestricted",
        string state = "Active", DateTimeOffset? boundary = null, DateTimeOffset? suspensionEffectiveAt = null,
        long? accountRevision = null, string basis = "Paid", Guid? term = null)
#pragma warning restore IB1004
    {
        await using var db = Open(RestrictedRuntimeRole.ConnectionStringFor(Migrator));
        var now = _clock.Now;
        var suspension = suspensionEffectiveAt is { } effectiveAt
            ? new CustomerSuspensionV1(restriction, effectiveAt, "Fixture suspension")
            : null;
        var snapshot = new EntitlementSnapshotV1(1, EntitlementSnapshotsV1.PolicyVersion, Guid.NewGuid(),
            binding.Account, binding.Shop, binding.Request, new(accountRevision ?? revision, now, restriction, null, suspension),
            new(revision, now, state, term ?? binding.Term, basis, now.AddDays(-1), end, boundary ?? end, 2, 3));
        var body = JsonSerializer.SerializeToUtf8Bytes(snapshot, EntitlementSnapshotsV1.Json);
        var proof = new VerifiedServiceAssertion(Guid.NewGuid(), "test-key", "test-public-key", now, now.AddMinutes(1),
            SignedServiceAssertion.Digest(body), "fixture-verified-assertion");
        var fence = new ShopLicenceFence(db, new LicenceActionPolicy(), _clock);
        var result = await new EntitlementProjectionStore(db, _clock, fence).ApplyAsync(snapshot, body, proof, Ct);
        Assert.False(result.IsError, result.IsError ? result.FirstError.Code : null);
        var ack = JsonSerializer.Deserialize<EntitlementAcknowledgementV1>(result.Value, EntitlementSnapshotsV1.Json);
        Assert.True(ack?.Outcome == "Applied", ack?.Disposition);
    }

    private protected async Task EnforceAsync(Guid shop)
    {
        await using var db = Open(Migrator);
        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"UPDATE public.shop_license_states SET enforcement_activated_at = {_clock.Now} WHERE shop_id = {shop}", Ct));
    }

    private protected async Task<Actor> OpenHistoricalShopAsync(
        HttpClient client,
        DateTimeOffset start,
        DateTimeOffset end,
        bool enforce = true)
    {
        var actor = await OpenShopAsync(client, start, end);
        await using var db = Open(Migrator);
        await LegacyOfflineExpiryHistory.SeedAsync(db, actor.Shop);
        if (enforce)
        {
            await EnforceAsync(actor.Shop);
        }

        return actor;
    }

    private protected static async Task<JsonElement> SyncInvoiceAsync(HttpClient client, JsonNode sale, string device = Device)
    {
        using var response = await client.PostAsJsonAsync("/api/sales/offline-sync", new { deviceId = device, sales = new[] { sale } }, Ct);
        return (await ReadSuccessAsync(response)).GetProperty("results")[0];
    }

    private protected static async Task<JsonElement> SubmitRecoveryBundleAsync(
        HttpClient client, Guid shopId, DateTimeOffset exportedAt, string operationId, JsonNode[] sales, string device = Device)
    {
        var invoices = new JsonArray(sales.Select(s => s.DeepClone()).ToArray());
        var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(invoices.ToJsonString())));
        using var response = await client.PostAsJsonAsync("/api/offline-reconciliation/recovery-submissions", new
        {
            operationId,
            bundle = new
            {
                format = "intelibill.offline-recovery",
                version = 1,
                shopId,
                deviceId = device,
                exportedAt,
                checksum,
                invoices,
            },
        }, Ct);
        return await ReadSuccessAsync(response);
    }

    private protected static async Task<JsonElement> GetCaseDetailAsync(HttpClient client, Guid caseId)
    {
        using var response = await client.GetAsync($"/api/offline-reconciliation/{caseId:D}", Ct);
        return await ReadSuccessAsync(response);
    }
}
