using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Replays the recorded bad-input requests for every business route (no credentials, malformed route values,
/// bad typed query values, empty and malformed bodies, wrong media types) and compares each normalised answer
/// with <c>wire-contracts/bad-input/</c>. The answers are today's behaviour, whatever their shape; a route that
/// moves to another handler type must answer the same. <c>UPDATE_WIRE_CONTRACTS=1</c> re-records them.
/// </summary>
public sealed class RouteBadInputContractTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Folder = "bad-input";
    private const string OwnerEmail = "mfa-enrollment.owner@example.test";

    [Fact]
    public async Task Every_business_route_answers_bad_input_as_recorded()
    {
        await using var host = await StartAsync();

        var groups = WireContractFiles.Updating ? RecordedCases(host.Api) : await ReadCasesAsync();
        var differences = new List<string>();
        foreach (var (group, cases) in groups)
        {
            foreach (var item in cases)
                differences.AddRange(await ReplayAsync(host.Callers, item));
            if (WireContractFiles.Updating)
                await WireContractFiles.WriteAsync(FileOf(group), new JsonObject { ["cases"] = new JsonArray([.. cases]) });
        }

        Assert.True(differences.Count == 0,
            $"{differences.Count} answers changed:\n" + string.Join("\n\n", differences.Take(15)));
    }

    [Fact]
    public async Task Every_business_route_in_the_inventory_has_recorded_bad_input_cases()
    {
        var inventory = await File.ReadAllLinesAsync(Path.Combine(ProjectPaths.Root, LicensingRouteInventoryTests.InventoryFile));
        var routes = inventory.Where(line => line.StartsWith("business\t", StringComparison.Ordinal))
            .Select(line => line.Split('\t'))
            .SelectMany(fields => fields[1].Split(',').Select(method => method + " " + fields[2]))
            .ToHashSet(StringComparer.Ordinal);

        var recorded = (await ReadCasesAsync()).SelectMany(group => group.Cases)
            .GroupBy(item => item["route"]!.GetValue<string>(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(item => item["case"]!.GetValue<string>()).ToArray(),
                StringComparer.Ordinal);

        var unrecorded = routes.Where(route => !recorded.ContainsKey(route)).Order(StringComparer.Ordinal).ToArray();
        var unknown = recorded.Keys.Where(route => !routes.Contains(route)).Order(StringComparer.Ordinal).ToArray();
        Assert.True(unrecorded.Length == 0, "Routes without recorded cases:\n" + string.Join('\n', unrecorded));
        Assert.True(unknown.Length == 0, "Recorded cases for routes that no longer exist:\n" + string.Join('\n', unknown));
        Assert.All(recorded, pair => Assert.Contains(RouteBadInputCases.Anonymous, pair.Value));
        Assert.All(recorded.Where(pair => !pair.Key.StartsWith("GET ", StringComparison.Ordinal)),
            pair => Assert.Contains("malformed-json", pair.Value));
    }

    private static async Task<IEnumerable<string>> ReplayAsync(WireContractCallers callers, JsonObject item)
    {
        var name = $"{item["route"]} [{item["case"]}]";
        using var response = await callers.SendAsync(item["request"]!.AsObject(), item["caller"]!.GetValue<string>());
        var actual = await WireResponseSnapshot.CaptureAsync(response);
        if (WireContractFiles.Updating)
        {
            item["response"] = actual;
            return [];
        }

        return WireContractFiles.Difference(name, item["response"], actual) is { } difference ? [difference] : [];
    }

    private static List<(string Group, List<JsonObject> Cases)> RecordedCases(LicensingApiFactory api)
    {
        foreach (var stale in WireContractFiles.List(Folder))
            File.Delete(WireContractFiles.PathOf(stale));
        return RouteBadInputCases.Build(api.Services.GetRequiredService<EndpointDataSource>())
            .GroupBy(item => item.Group, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => (group.Key, group.Select(item => item.Case)
                .OrderBy(item => item["route"]!.GetValue<string>(), StringComparer.Ordinal).ToList()))
            .ToList();
    }

    private static async Task<List<(string Group, List<JsonObject> Cases)>> ReadCasesAsync()
    {
        var groups = new List<(string, List<JsonObject>)>();
        foreach (var file in WireContractFiles.List(Folder))
        {
            var content = await WireContractFiles.ReadAsync(file);
            groups.Add((Path.GetFileNameWithoutExtension(file),
                content["cases"]!.AsArray().Select(node => node!.AsObject()).ToList()));
        }

        Assert.NotEmpty(groups);
        return groups;
    }

    private static string FileOf(string group) => Path.Combine(Folder, group + ".json");

    private async Task<ContractHost> StartAsync()
    {
        var runtime = await new MfaEnrollmentTests(database).SignInDatabaseAsync();
        var clock = new OwnerBootstrapTests.TestClock();
        var delegationKey = TestRsaKeys.Create(TestRsaKeyPurpose.BillingDelegation);
        var settings = MfaEnrollmentTests.SignInMfaSettings();
        settings["AdminSessions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        settings[$"MerchantBillingVerification:PublicKeys:{BillingDelegationFixture.KeyId}"] =
            delegationKey.ExportSubjectPublicKeyInfoPem();
        var api = new LicensingApiFactory(runtime, clock: clock, settings: settings);
        var (enrollment, password, seed) = await MfaEnrollmentTests.EnrollSignInOwnerAsync(api, clock);
        enrollment.Dispose();
        using var owner = await AuditHistoryTests.SignInAsync(api, clock, OwnerEmail, password, seed);
        var csrf = await CatalogueAdminFixture.ProofAsync(owner);
        var client = AuditHistoryTests.RawClient(api);
        return new ContractHost(api, client, delegationKey,
            new WireContractCallers(client, owner.SnapshotCookies(), csrf!, delegationKey, clock));
    }

    private sealed record ContractHost(LicensingApiFactory Api, HttpClient Client, RSA DelegationKey,
        WireContractCallers Callers) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            DelegationKey.Dispose();
            await Api.DisposeAsync();
        }
    }
}
