using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Pins every route the licensing host serves, as read from the running endpoint table, so a route that moves
/// between Minimal API and MVC keeps its path, verbs, constraints and authorization. Rewrite the expectation
/// with <c>UPDATE_ROUTE_INVENTORY=1</c> after reviewing the change.
/// </summary>
public sealed class LicensingRouteInventoryTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    internal const string InventoryFile = "tests/backend/licensing/integration/licensing-route-inventory.tsv";

    // Literal paths, not the contract constants: a renamed constant must not move a signed route silently.
    // These verify a signed service assertion themselves; every other /internal route uses billing delegation.
    private static readonly string[] SignedServicePaths =
    [
        "* /internal/licensing/v1/billing-change-hints",
        "* /internal/licensing/v1/billing-change-hints/negotiate",
        "POST /internal/licensing/v1/customer/affiliation-decisions",
        "POST /internal/licensing/v1/customer/shop-trial-consents",
        "POST /internal/licensing/v1/merchant-events/acknowledgement",
        "POST /internal/licensing/v1/merchant-events/capacity-reduction",
        "POST /internal/licensing/v1/merchant-events/capacity-reservation",
        "POST /internal/licensing/v1/merchant-events/coverage-replacement-consent",
        "POST /internal/licensing/v1/merchant-events/coverage-replacement-exception-consent",
        "POST /internal/licensing/v1/merchant-events/coverage-replacement-exception-receipt",
        "POST /internal/licensing/v1/merchant-events/coverage-slot-consent",
        "POST /internal/licensing/v1/merchant-events/coverage-transfer-consent",
        "POST /internal/licensing/v1/merchant-events/coverage-transfer-receipt",
        "POST /internal/licensing/v1/merchant-events/device-observation",
        "POST /internal/licensing/v1/merchant-events/reconciliation",
        "POST /internal/licensing/v1/shop-registrations",
    ];

    private const string DelegatedPrefix = "/internal/licensing/v1/customer/";
    internal const string DelegationScheme = "MerchantBillingDelegation";
    private static readonly SemaphoreSlim RowsGate = new(1, 1);
    private static IReadOnlyList<RouteInventoryRows.Row>? s_rows;

    [Fact]
    public async Task Runtime_routes_match_the_checked_in_inventory()
    {
        var rows = await ReadRowsAsync();

        var failure = await RouteInventoryRows.MatchFileAsync(Path.Combine(ProjectPaths.Root, InventoryFile), rows);

        Assert.True(failure.Length == 0, failure);
    }

    [Fact]
    public async Task No_route_is_registered_twice_for_the_same_verb()
    {
        var rows = await ReadRowsAsync();

        Assert.Empty(RouteInventoryRows.Duplicates(rows));
    }

    [Fact]
    public async Task Signed_service_routes_keep_their_exact_external_paths()
    {
        var rows = await ReadRowsAsync();

        var internalRows = rows.Where(row => row.Path.StartsWith("/internal/", StringComparison.Ordinal)).ToArray();
        var signedService = internalRows.Where(row => !IsDelegated(row))
            .SelectMany(row => row.Methods.Split(',').Select(method => method + " " + row.Path))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(SignedServicePaths.Order(StringComparer.Ordinal), signedService);
        Assert.All(internalRows.Where(IsDelegated),
            row => Assert.StartsWith(DelegatedPrefix, row.Path, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_provider_console_route_declares_authorization_or_anonymous_access()
    {
        var rows = await ReadRowsAsync();

        Assert.Empty(rows.Where(row => row.Path.StartsWith("/api/admin/", StringComparison.Ordinal)
                && row.Authorization == "-" && row.Anonymous == "-")
            .Select(row => row.ToString()));
    }

    [Fact]
    public void Inventory_comparison_detects_added_removed_and_changed_rows()
    {
        const string known = "business\tGET\t/a\t-\tanonymous\t-\t-\t-";
        const string changed = "business\tGET\t/a\tschemes=X;requirements=authenticated\t-\t-\t-\t-";
        const string added = "business\tPOST\t/b\t-\tanonymous\t-\t-\t-";

        Assert.Empty(RouteInventoryRows.Compare([known], [known]));
        Assert.NotEmpty(RouteInventoryRows.Compare([known], [known, added]));
        Assert.NotEmpty(RouteInventoryRows.Compare([known], []));
        Assert.NotEmpty(RouteInventoryRows.Compare([known], [changed]));
    }

    [Fact]
    public void Duplicate_check_catches_verb_wildcards_and_renamed_parameters()
    {
        RouteInventoryRows.Row Row(string methods, string path) => new("business", methods, path, "-", "-", "-", "-", "-");

        Assert.Single(RouteInventoryRows.Duplicates([Row("GET", "/a/{id:guid}"), Row("GET", "/a/{key}")]));
        Assert.Single(RouteInventoryRows.Duplicates([Row("*", "/a/{id}"), Row("POST", "/a/{id}")]));
        Assert.Empty(RouteInventoryRows.Duplicates([Row("GET", "/a/{id}"), Row("POST", "/a/{id}"), Row("GET", "/a/list")]));
    }

    internal static bool IsDelegated(RouteInventoryRows.Row row) =>
        row.Authorization.StartsWith($"schemes={DelegationScheme};", StringComparison.Ordinal);

    // One host serves every fact: the endpoint table does not change between them.
    internal async Task<IReadOnlyList<RouteInventoryRows.Row>> ReadRowsAsync()
    {
        await RowsGate.WaitAsync();
        try
        {
            return s_rows ??= await DescribeAsync();
        }
        finally
        {
            RowsGate.Release();
        }
    }

    private async Task<IReadOnlyList<RouteInventoryRows.Row>> DescribeAsync()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(new byte[32]);
        await using var api = new LicensingApiFactory(runtime, settings: settings);
        return await RouteInventoryRows.DescribeAsync(api.Services.GetRequiredService<EndpointDataSource>(),
            api.Services.GetRequiredService<IAuthorizationPolicyProvider>(), _ => "-");
    }
}
