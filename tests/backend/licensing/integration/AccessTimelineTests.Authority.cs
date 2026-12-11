using System.Buffers.Text;
using System.Net;
using System.Text.Json;
using Intelibill.Licensing.Application.Reporting;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
public sealed partial class AccessTimelineTests
#pragma warning restore CA1506
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly string[] BillingAndSecurity =
        ["Access", "Commercial", "Finance", "Restrictions", "Closures", "Devices", "Propagation"];

    /// <summary>
    /// The live session and grant decide before any page parameter is judged: a reader without a grant gets 403 and an
    /// ended session gets 401 even for an invalid page. Only a reader then learns that a cursor was tampered with,
    /// forged in plain text or incomplete.
    /// </summary>
    [Fact]
    public async Task AuthorityPrecedesPageValidationAndCursorIntegrity()
    {
        await using var fixture = await StartAsync();
        var (owner, account) = await OpenPaidShopAsync(fixture);
        await OpenPaidShopAsync(fixture, owner, account);
        using var platform = await SignInPlatformAsync(fixture);
        foreach (var path in InvalidPages(account))
        {
            using var denied = await platform.SendAsync(HttpMethod.Get, path);
            Assert.Equal(
                (HttpStatusCode.Forbidden, "Reporting.AccessDenied"),
                (denied.StatusCode, await CatalogueAdminFixture.CodeAsync(denied)));
        }

        using var support = await SignInRoleAsync(fixture, platform, "support", "access-timeline-cursor-support@example.test");
        var (_, cursor) = await PageAsync(support, OverviewPath(account, query: "limit=1"));
        Assert.NotNull(cursor);
        var protector = fixture.Hosts.Licensing.Services.GetRequiredService<IReportingCursorProtector>();
        const string kind = ReadAccessOverviewQueryHandler.Kind;
        var incomplete = new ReportingCursor(1, kind, account, null, Expected["support"], LastShop: owner.ShopId)
            .Encode(protector);
        var plain = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new ReportingCursor(1, kind,
            account, null, Expected["support"], "forged", owner.ShopId), WebJson));
        foreach (var forged in new[] { Tamper(cursor!), incomplete, plain })
        {
            using var refused = await support.SendAsync(HttpMethod.Get, OverviewPath(account, query: After(forged, 1)));
            Assert.Equal((HttpStatusCode.BadRequest, "Reporting.InvalidPage"),
                (refused.StatusCode, await CatalogueAdminFixture.CodeAsync(refused)));
        }
        Assert.Single((await PageAsync(support, OverviewPath(account, query: After(cursor!, 1)))).Items);

        await EndSessionAsync(fixture, "ACCESS-TIMELINE-CURSOR-SUPPORT@EXAMPLE.TEST");
        foreach (var path in InvalidPages(account).Append(OverviewPath(account, query: After(Tamper(cursor!), 1))))
        {
            // The provider session layer refuses the ended session before any page parameter is read.
            using var ended = await support.SendAsync(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.Unauthorized, ended.StatusCode);
            Assert.DoesNotContain("Reporting.", await ended.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    /// <summary>A grant holding several capabilities sees the union of their sections, and nothing beyond it.</summary>
    [Fact]
    public async Task CombinedGrantJoinsOnlyPermittedSections()
    {
        await using var fixture = await StartAsync();
        var (owner, account) = await OpenPaidShopAsync(fixture);
        using var platform = await SignInPlatformAsync(fixture);
        var catalogue = fixture.Trial.Catalogue;
        const string email = "access-timeline-combined@example.test";
        var seed = await catalogue.EnrollOperatorAsync(platform, email);
        await CatalogueAdminFixture.GrantAsync(platform, email, "billing", "security-administrator");
        using var combined = await catalogue.SignInOperatorAsync(seed, email);
        if (fixture.Transport.LeaseClock.Now < catalogue.Clock.GetUtcNow())
        {
            fixture.Transport.LeaseClock.Now = catalogue.Clock.GetUtcNow();
        }

        await AssertPartitionsAsync(combined, account, owner.ShopId, BillingAndSecurity);
    }

    private static string[] InvalidPages(Guid account) =>
        [OverviewPath(account, query: "limit=0"), TimelinePath(account, query: "limit=101"),
            OverviewPath(account, query: "after=not-a-cursor"), TimelinePath(account, query: "after=not-a-cursor")];

    private static string Tamper(string cursor)
    {
        var bytes = Base64Url.DecodeFromChars(cursor);
        bytes[bytes.Length / 2] ^= 0x5a;
        return Base64Url.EncodeToString(bytes);
    }

    private static Task EndSessionAsync(EntitlementDeliveryFixture fixture, string email) =>
        LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            UPDATE admin_sessions SET revoked_at = last_seen_at
            WHERE admin_id = (SELECT id FROM admin_identities WHERE email = '{email}') AND revoked_at IS NULL
            """);
}
