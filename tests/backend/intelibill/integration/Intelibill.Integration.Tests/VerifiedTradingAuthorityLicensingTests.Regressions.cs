using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using static Intelibill.Application.Common.Licensing.LicenceOutcome;

namespace Intelibill.Integration.Tests;

public sealed partial class VerifiedTradingAuthorityLicensingTests
{
    private const string Unavailable = "Licence.VerificationUnavailable";

    [Fact]
    public async Task Future_dated_proof_never_ripens_into_trading_authority()
    {
        _clock.Now = EntitlementSnapshotsV1.Instant(TimeProvider.System);
        using var signer = RSA.Create(2048);
        var transport = new FixtureTransport();
        var host = MerchantHost(signer, transport);
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var (shop, token) = await EnrollShopAsync(client);
        var binding = await BindShopAsync(shop);
        var receivedAt = _clock.Now;
        var stamped = receivedAt.AddDays(1);
        var body = SnapshotBody(binding, stamped, receivedAt.AddDays(10));
        var receipt = await PostSnapshotAsync(client, signer, body);

        await AssertTradingAsync(binding, receivedAt, Blocked, Unavailable);
        await AssertTradingAsync(binding, stamped, Blocked, Unavailable);

        await host.DisposeAsync();
        using var restarted = MerchantHost(signer, transport);
        using var afterRestart = CreateClient(restarted);
        afterRestart.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(receipt, await PostSnapshotAsync(afterRestart, signer, body));
        await AssertTradingAsync(binding, stamped.AddMinutes(1), Blocked, Unavailable);

        var coherent = stamped.AddMinutes(2);
        _clock.Now = coherent;
        await PostSnapshotAsync(afterRestart, signer, SnapshotBody(binding, coherent, receivedAt.AddDays(10), revision: 2));
        await AssertTradingAsync(binding, coherent, Allowed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Signed_expiry_survives_an_incoherent_sibling_account_head(bool coherentExpiry)
    {
        _clock.Now = EntitlementSnapshotsV1.Instant(TimeProvider.System);
        using var signer = RSA.Create(2048);
        using var host = MerchantHost(signer, new());
        await host.InitializeAsync();
        using var expiredClient = CreateClient(host);
        using var activeClient = CreateClient(host);
        var (expiredShop, _) = await EnrollShopAsync(expiredClient);
        var (activeShop, _) = await EnrollShopAsync(activeClient);
        var expired = await BindShopAsync(expiredShop);
        var active = await BindShopAsync(activeShop, expired.AccountId);
        var expiryStamp = coherentExpiry ? _clock.Now : _clock.Now.AddDays(1);
        var expectedStatus = coherentExpiry ? HttpStatusCode.Forbidden : HttpStatusCode.ServiceUnavailable;
        var expectedCode = coherentExpiry ? "Licence.Expired" : Unavailable;
        await PostSnapshotAsync(expiredClient, signer, WaitingSnapshotBody(expired, expiryStamp, "Expired", null));
        await AssertAuthorityCodeAsync(expiredClient, expiredShop, expectedStatus, expectedCode);

        var snapshot = JsonSerializer.Deserialize<EntitlementSnapshotV1>(
            SnapshotBody(active, _clock.Now, _clock.Now.AddDays(10)), EntitlementSnapshotsV1.Json)!;
        var badAccount = snapshot with { Account = new(2, _clock.Now.AddDays(1), "Unrestricted", null) };
        await PostSnapshotAsync(activeClient, signer, JsonSerializer.SerializeToUtf8Bytes(badAccount, EntitlementSnapshotsV1.Json));
        await AssertAuthorityCodeAsync(activeClient, activeShop, HttpStatusCode.ServiceUnavailable, Unavailable);
        await AssertAuthorityCodeAsync(expiredClient, expiredShop, expectedStatus, expectedCode);
    }

    [Theory]
    [InlineData(999_999, true)]
    [InlineData(1_000_000, false)]
    public async Task Proof_may_only_be_stamped_within_its_signing_second(int microseconds, bool coherent)
    {
        var binding = await SeedAsync();
        var signedAt = _clock.Now;
        var stamped = signedAt.AddMicroseconds(microseconds);
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, binding, stamped, stamped, VerifiedAt.AddDays(10));
        }

        var readAt = signedAt.AddSeconds(2);
        if (coherent)
        {
            await AssertTradingAsync(binding, readAt, Allowed);
        }
        else
        {
            await AssertTradingAsync(binding, readAt, Blocked, Unavailable);
        }
    }

    [Fact]
    public async Task Sibling_account_proof_is_judged_without_exposing_it_to_the_shop()
    {
        var shop = await SeedAsync();
        var sibling = await SeedAsync(shop.AccountId);
        var end = VerifiedAt.AddDays(10);
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, shop, VerifiedAt, VerifiedAt, end);
        }

        var later = VerifiedAt.AddHours(1);
        _clock.Now = later;
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, sibling, later, later, end, accountRevision: 2);
        }

        await AssertTradingAsync(shop, later, Allowed);
        await AssertEvidenceHiddenAsync(shop, sibling);

        var futureAccount = later.AddDays(1);
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, sibling, futureAccount, later, end, shopRevision: 2, accountRevision: 3);
        }

        await AssertTradingAsync(shop, futureAccount.AddMinutes(1), Blocked, Unavailable);

        _clock.Now = later;
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, sibling, futureAccount.AddMinutes(1), later, end, 3, "Security", 4);
        }

        await AssertTradingAsync(shop, later, Blocked, "Licence.SecuritySuspended");
    }

    [Fact]
    public async Task Proof_issuance_reaches_sibling_evidence_under_a_schema_owner_without_superuser_rights()
    {
        var shop = await SeedAsync();
        var sibling = await SeedAsync(shop.AccountId);
        await using (var db = CreateDb())
        {
            await ApplyAsync(db, shop, VerifiedAt, VerifiedAt, VerifiedAt.AddDays(10));
        }

        await using (var db = CreateDb())
        {
            await ApplyAsync(db, sibling, _clock.Now, _clock.Now, VerifiedAt.AddDays(10), accountRevision: 2);
        }

        await using var owner = CreateDb(owner: true);
        await using var transaction = await owner.Database.BeginTransactionAsync(Ct);
        await owner.Database.ExecuteSqlRawAsync(TransferLicensingOwnership($"vta_schema_owner_{Guid.NewGuid():N}"), Ct);
        await owner.Database.ExecuteSqlAsync($"SELECT set_config('app.active_shop_id', {shop.ShopId.ToString("D")}, true)", Ct);
        await owner.Database.ExecuteSqlRawAsync("SET LOCAL ROLE intelibill_app", Ct);

        var issued = await owner.Database.SqlQuery<Domain.Policies.LicenseProofIssuance>(
            $"SELECT * FROM public.merchant_licence_proof_issuance({shop.ShopId})").ToListAsync(Ct);
        var proof = Assert.Single(issued);
        Assert.Equal(_clock.Now, proof.ShopIssuedAt);
        Assert.Equal(_clock.Now, proof.AccountIssuedAt);
        Assert.Equal(0, await owner.Set<LicenseGrantEvidence>().CountAsync(row => row.ShopId == sibling.ShopId, Ct));
        await transaction.RollbackAsync(Ct);
    }

    // Re-owns the objects as a plain role, rewriting only the owner named by each migrated policy.
    private static string TransferLicensingOwnership(string roleName) => $$"""
        CREATE ROLE {{roleName}} NOLOGIN NOSUPERUSER NOBYPASSRLS;
        DO $$ DECLARE policy record; BEGIN
            FOR policy IN SELECT p.polname, p.polrelid::regclass AS relation, pg_get_expr(p.polqual, p.polrelid) AS rule
                FROM pg_policy p WHERE p.polrelid = ANY (ARRAY['public.license_grant_evidence',
                    'public.shop_license_states', 'public.account_license_restrictions']::regclass[]) LOOP
                EXECUTE format('ALTER POLICY %I ON %s USING (%s)', policy.polname, policy.relation,
                    replace(policy.rule, quote_literal(current_user), quote_literal('{{roleName}}')));
                EXECUTE format('ALTER TABLE %s OWNER TO {{roleName}}', policy.relation);
            END LOOP;
        END $$;
        GRANT SELECT ON public.shop_affiliation_consent_events, public.merchant_transfer_decisions TO {{roleName}};
        ALTER FUNCTION public.original_licence_proof_issuance(uuid) OWNER TO {{roleName}};
        ALTER FUNCTION public.merchant_licence_proof_issuance(uuid) OWNER TO {{roleName}};
        """;

    private async Task AssertEvidenceHiddenAsync(Binding shop, Binding sibling)
    {
        await using var db = CreateDb();
        await using var transaction = await BeginScopedAsync(db, shop.ShopId);
        Assert.Equal(0, await db.Set<LicenseGrantEvidence>().CountAsync(row => row.ShopId == sibling.ShopId, Ct));
    }

    [Theory]
    [InlineData("PendingActivation", false)]
    [InlineData("Scheduled", true)]
    public async Task Waiting_state_becomes_an_outage_at_the_authority_cutoff(string state, bool laterBoundary)
    {
        _clock.Now = EntitlementSnapshotsV1.Instant(TimeProvider.System);
        using var signer = RSA.Create(2048);
        using var host = MerchantHost(signer, new FixtureTransport());
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var (shop, _) = await EnrollShopAsync(client);
        var binding = await BindShopAsync(shop);
        var verified = _clock.Now.AddHours(-47).AddMinutes(-59);
        DateTimeOffset? boundary = laterBoundary ? verified.AddDays(10) : null;
        await PostSnapshotAsync(client, signer, WaitingSnapshotBody(binding, verified, state, boundary));

        var cutoff = verified.AddHours(48);
        _clock.Now = cutoff.AddMicroseconds(-1);
        await AssertAuthorityCodeAsync(client, shop, HttpStatusCode.Forbidden, "Licence.PendingActivation");
        _clock.Now = cutoff;
        await AssertAuthorityCodeAsync(client, shop, HttpStatusCode.ServiceUnavailable, Unavailable);
    }

    private static async Task AssertAuthorityCodeAsync(HttpClient client, Guid shop, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync($"/api/licensing/shops/{shop:D}/trading-authority", Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(status == response.StatusCode, text);
        using var body = JsonDocument.Parse(text);
        Assert.Equal(code, body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task New_shop_awaiting_its_first_grant_keeps_owner_setup_only()
    {
        var binding = await SeedAsync();
        await AssertTradingAsync(binding, _clock.Now, RequiresOwnerSetup, action: LicenceAction.BasicShopSetup);
        await AssertTradingAsync(binding, _clock.Now, Blocked, Unavailable);
        await AssertTradingAsync(binding, _clock.Now, Blocked, Unavailable, LicenceAction.OperationalCapacity);

        var restricted = new AccountLicenseRestriction();
        restricted.Apply(1, VerifiedAt, "Security", null, Guid.NewGuid());
        var decision = new LicenceActionPolicy().Decide(LicenceAction.BasicShopSetup, null, restricted, null, _clock.Now);
        Assert.Equal(Blocked, decision.Outcome);
        Assert.Equal("Licence.SecuritySuspended", decision.Denial?.Code);

        await using (var db = CreateDb())
        {
            await ApplyAsync(db, binding, VerifiedAt, VerifiedAt, VerifiedAt.AddDays(10), restriction: "Security",
                state: "PendingActivation");
        }

        await AssertTradingAsync(binding, _clock.Now, Blocked, "Licence.SecuritySuspended", LicenceAction.BasicShopSetup);
    }
}
