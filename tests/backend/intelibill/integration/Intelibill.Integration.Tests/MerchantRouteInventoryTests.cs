using Intelibill.Application.Common.Licensing;
using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

/// <summary>
/// Pins every route the merchant host serves, as read from the running endpoint table, with its licence-action
/// classification, so a route that moves between Minimal API and MVC keeps its path, verbs, constraints,
/// authorization and classification. Rewrite the expectation with <c>UPDATE_ROUTE_INVENTORY=1</c> after review.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class MerchantRouteInventoryTests(PostgreSqlTestFixture fixture)
{
    private const string InventoryFile =
        "tests/backend/intelibill/integration/Intelibill.Integration.Tests/merchant-route-inventory.tsv";

    // Literal paths, not the contract constants: licensing signs these paths, so they must never move silently.
    private static readonly string[] SignedReceiverPaths =
    [
        "POST /internal/licensing/v1/capacity-reductions/consume",
        "POST /internal/licensing/v1/capacity-reductions/manifest",
        "POST /internal/licensing/v1/capacity-reductions/reserve",
        "POST /internal/licensing/v1/capacity-reservations/consume",
        "POST /internal/licensing/v1/capacity-reservations/reserve",
        "POST /internal/licensing/v1/coverage-replacement-exceptions/abort",
        "POST /internal/licensing/v1/coverage-replacement-exceptions/consume",
        "POST /internal/licensing/v1/coverage-replacement-exceptions/prepare",
        "POST /internal/licensing/v1/coverage-transfers/apply",
        "POST /internal/licensing/v1/coverage-transfers/check-shop-authority",
        "POST /internal/licensing/v1/entitlements",
        "POST /internal/merchant/v1/capacity-reductions/observe",
        "POST /internal/merchant/v1/closures/validate",
        "POST /internal/merchant/v1/licensing/notice-recipients",
    ];

    private static readonly SemaphoreSlim RowsGate = new(1, 1);
    private static IReadOnlyList<RouteInventoryRows.Row>? s_rows;

    [Fact]
    public async Task Runtime_routes_match_the_checked_in_inventory()
    {
        var rows = await ReadRowsAsync();

        var failure = await RouteInventoryRows.MatchFileAsync(Path.Combine(FindRoot(), InventoryFile), rows);

        Assert.True(failure.Length == 0, failure);
    }

    [Fact]
    public async Task No_route_is_registered_twice_for_the_same_verb()
    {
        var rows = await ReadRowsAsync();

        Assert.Empty(RouteInventoryRows.Duplicates(rows));
    }

    [Fact]
    public async Task Signed_internal_receiver_routes_keep_their_exact_external_paths()
    {
        var rows = await ReadRowsAsync();

        var actual = rows.Where(row => row.Path.StartsWith("/internal/", StringComparison.Ordinal))
            .SelectMany(row => row.Methods.Split(',').Select(method => method + " " + row.Path))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(SignedReceiverPaths.Order(StringComparer.Ordinal), actual);
    }

    // One host serves every fact: the endpoint table does not change between them.
    private async Task<IReadOnlyList<RouteInventoryRows.Row>> ReadRowsAsync()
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
        using var factory = new ApiWebApplicationFactory(fixture);
        await factory.InitializeAsync();
        return await RouteInventoryRows.DescribeAsync(factory.Services.GetRequiredService<EndpointDataSource>(),
            factory.Services.GetRequiredService<IAuthorizationPolicyProvider>(), Classification);
    }

    private static string Classification(RouteEndpoint endpoint)
    {
        var actions = endpoint.Metadata.OfType<LicenceActionAttribute>().Select(item => item.Action.ToString())
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var source = endpoint.Metadata.GetMetadata<SuspensionAtSourceAttribute>() is { } atSource
            ? atSource.CheckRecovery ? "recover-then-source" : "source"
            : "request";
        return "licence=" + (actions.Length == 0 ? "-" : string.Join(',', actions)) + ";suspension=" + source;
    }

    private static string FindRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "global.json")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        return root.FullName;
    }
}
