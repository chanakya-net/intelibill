using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Intelibill.Tests.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Replays the recorded bad-input requests for every business route (no credentials, malformed route values,
/// bad and repeated typed query values, empty, malformed and serializer-sensitive bodies, wrong and missing media
/// types) and compares each normalised answer with <c>wire-contracts/bad-input/</c>. The answers are today's
/// behaviour, whatever their shape; a route that moves to another handler type must answer the same.
/// <c>UPDATE_WIRE_CONTRACTS=1</c> re-records the answers: every recorded case is kept in its file, cases are only
/// added for new routes or new case kinds, and only routes gone from the endpoint table lose theirs.
/// </summary>
public sealed class RouteBadInputContractTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    private const string Folder = "bad-input";

    // Every grant an operator can hold, so provider routes judge the body after the authority check.
    private static readonly string[] OperatorGrants =
        ["shop-registrations.read", "support", "billing", "licensing-manager", "security-administrator"];

    [Fact]
    public async Task Every_business_route_answers_bad_input_as_recorded()
    {
        await using var host = await StartAsync();
        var groups = await ReadCasesAsync(allowEmpty: WireContractFiles.Updating);
        if (WireContractFiles.Updating)
        {
            groups = await MergeNewCasesAsync(host, groups);
        }
        else
        {
            await RequireBuiltCasesAsync(host, groups);
        }

        var differences = new List<string>();
        foreach (var (group, cases) in groups)
        {
            // Budgets charged by one group must not decide the answers of the next.
            await ResetBudgetsAsync(host.Fixture.Superuser);
            foreach (var item in cases)
            {
                differences.AddRange(await ReplayAsync(host.Callers, item));
            }

            if (WireContractFiles.Updating)
            {
                await WireContractFiles.WriteAsync(FileOf(group), new JsonObject { ["cases"] = new JsonArray([.. cases]) });
            }
        }

        Assert.True(differences.Count == 0,
            $"{differences.Count} answers changed:\n" + string.Join("\n\n", differences.Take(15)));
    }

    [Fact]
    public async Task Every_business_route_in_the_inventory_keeps_its_recorded_bad_input_cases()
    {
        var inventory = await File.ReadAllLinesAsync(Path.Combine(ProjectPaths.Root, LicensingRouteInventoryTests.InventoryFile));
        var required = inventory.Where(line => line.StartsWith("business\t", StringComparison.Ordinal))
            .Select(line => line.Split('\t'))
            .Select(fields => new RouteInventoryRows.Row(fields[0], fields[1], fields[2], fields[3], fields[4], fields[5],
                fields[6], fields[7]))
            .SelectMany(row => row.Methods.Split(',').Select(method => (Route: method + " " + row.Path,
                Cases: RouteBadInputCases.RequiredCases(method, row.Path, RouteBadInputCases.Caller(row)).ToArray())))
            .ToDictionary(item => item.Route, item => item.Cases, StringComparer.Ordinal);

        var recorded = (await ReadCasesAsync(allowEmpty: false)).SelectMany(group => group.Cases)
            .GroupBy(item => item["route"]!.GetValue<string>(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(item => item["case"]!.GetValue<string>()).ToHashSet(),
                StringComparer.Ordinal);

        var missing = required.SelectMany(pair => pair.Value
                .Where(name => !recorded.TryGetValue(pair.Key, out var cases) || !cases.Contains(name))
                .Select(name => $"{pair.Key} [{name}]"))
            .Order(StringComparer.Ordinal).ToArray();
        var unknown = recorded.Keys.Where(route => !required.ContainsKey(route)).Order(StringComparer.Ordinal).ToArray();
        Assert.True(missing.Length == 0, $"{missing.Length} required cases are not recorded:\n" + string.Join('\n', missing.Take(40)));
        Assert.True(unknown.Length == 0, "Recorded cases for routes that no longer exist:\n" + string.Join('\n', unknown));
    }

    private static async Task RequireBuiltCasesAsync(ContractHost host, List<(string Group, List<JsonObject> Cases)> groups)
    {
        var services = host.Fixture.Api.Services;
        var built = await RouteBadInputCases.BuildAsync(services.GetRequiredService<EndpointDataSource>(),
            services.GetRequiredService<IAuthorizationPolicyProvider>());
        var recorded = groups.SelectMany(group => group.Cases).Select(Key).ToHashSet(StringComparer.Ordinal);
        var missing = built.Select(item => Key(item.Case)).Where(key => !recorded.Contains(key))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(missing.Length == 0,
            $"{missing.Length} built bad-input cases are not recorded:\n" + string.Join('\n', missing));
    }

    // Answers whose order or row version PostgreSQL decides: audit events recorded in the same instant and the
    // administrators created in the same instant, and every row version (xmin). Everything else is compared.
    private static readonly Dictionary<string, Action<JsonNode>> VolatileAnswers = new(StringComparer.Ordinal)
    {
        ["GET /api/admin/users"] = body =>
        {
            foreach (var item in body["items"]?.AsArray() ?? [])
            {
                item!["version"] = "{row-version}";
            }

            Reorder(body, item => item["email"]?.ToJsonString());
        },
        ["GET /api/admin/audit"] = body =>
        {
            foreach (var item in body["items"]?.AsArray() ?? [])
            {
                foreach (var side in new[] { "before", "after" })
                {
                    if (item![side] is JsonObject state && state["version"] is JsonValue)
                    {
                        state["version"] = "{row-version}";
                    }
                }
            }

            Reorder(body, item => item["occurredAt"]?.ToJsonString() + " " + item["action"]?.ToJsonString());
        },
    };

    // Rows written in the same instant come back in the order PostgreSQL finds them.
    private static void Reorder(JsonNode body, Func<JsonNode, string?> key)
    {
        if (body["items"] is not JsonArray items)
        {
            return;
        }

        var ordered = items.Select(item => item!.DeepClone()).OrderBy(key, StringComparer.Ordinal).ToArray();
        items.Clear();
        foreach (var item in ordered)
        {
            items.Add(item);
        }
    }

    private static async Task<IEnumerable<string>> ReplayAsync(WireContractCallers callers, JsonObject item)
    {
        var name = $"{item["route"]} [{item["case"]}]";
        using var response = await callers.SendAsync(item["request"]!.AsObject(), item["caller"]!.GetValue<string>());
        var actual = await WireResponseSnapshot.CaptureAsync(response,
            VolatileAnswers.GetValueOrDefault(item["route"]!.GetValue<string>()));
        if (WireContractFiles.Updating)
        {
            item["response"] = actual;
            return [];
        }

        return WireContractFiles.Difference(name, item["response"], actual) is { } difference ? [difference] : [];
    }

    // Probed on the replay host before the replay starts; the reset between groups clears what probing charged.
    private static async Task<List<(string Group, List<JsonObject> Cases)>> MergeNewCasesAsync(ContractHost host,
        List<(string Group, List<JsonObject> Cases)> recorded)
    {
        var services = host.Fixture.Api.Services;
        var built = await RouteBadInputCases.BuildAsync(services.GetRequiredService<EndpointDataSource>(),
            services.GetRequiredService<IAuthorizationPolicyProvider>());
        var live = built.Select(item => item.Case["route"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var fileOfRoute = new Dictionary<string, string>(StringComparer.Ordinal);
        var known = new HashSet<string>(StringComparer.Ordinal);
        var groups = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        foreach (var (group, cases) in recorded)
        {
            var kept = cases.Where(item => live.Contains(item["route"]!.GetValue<string>())).ToList();
            foreach (var item in kept)
            {
                fileOfRoute.TryAdd(item["route"]!.GetValue<string>(), group);
                known.Add(Key(item));
            }

            groups[group] = kept;
        }

        var added = built.Where(item => !known.Contains(Key(item.Case))).ToList();
        foreach (var (group, item) in added)
        {
            var file = fileOfRoute.GetValueOrDefault(item["route"]!.GetValue<string>(), group);
            if (!groups.TryGetValue(file, out var cases))
            {
                groups[file] = cases = [];
            }

            cases.Add(item);
        }

        await DelegatedActionDiscovery.AssignAsync(host.Callers, added.Select(item => item.Case),
            groups.Values.SelectMany(cases => cases));
        foreach (var stale in groups.Where(pair => pair.Value.Count == 0).Select(pair => pair.Key).ToArray())
        {
            File.Delete(WireContractFiles.PathOf(FileOf(stale)));
            groups.Remove(stale);
        }

        return groups.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => (pair.Key, pair.Value.OrderBy(item => item["route"]!.GetValue<string>(), StringComparer.Ordinal)
                .ThenBy(item => item["case"]!.GetValue<string>(), StringComparer.Ordinal).ToList()))
            .ToList();
    }

    private static string Key(JsonObject item) => item["route"]!.GetValue<string>() + " " + item["case"]!.GetValue<string>();

    private static async Task<List<(string Group, List<JsonObject> Cases)>> ReadCasesAsync(bool allowEmpty)
    {
        var groups = new List<(string, List<JsonObject>)>();
        foreach (var file in WireContractFiles.List(Folder))
        {
            var content = await WireContractFiles.ReadAsync(file);
            groups.Add((Path.GetFileNameWithoutExtension(file),
                content["cases"]!.AsArray().Select(node => node!.DeepClone().AsObject()).ToList()));
        }

        Assert.True(allowEmpty || groups.Count > 0, "No recorded bad-input cases.");
        return groups;
    }

    private static string FileOf(string group) => Path.Combine(Folder, group + ".json");

    private static async Task ResetBudgetsAsync(NpgsqlConnectionStringBuilder superuser)
    {
        await using var connection = new NpgsqlConnection(superuser.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "DELETE FROM public.bootstrap_rate_buckets; DELETE FROM public.admin_sign_in_buckets;", connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<ContractHost> StartAsync()
    {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var delegationKey = TestRsaKeys.Create(TestRsaKeyPurpose.BillingDelegation);
#pragma warning restore CA2000
        var settings = new Dictionary<string, string?>
        {
            [$"MerchantBillingVerification:PublicKeys:{BillingDelegationFixture.KeyId}"] =
                delegationKey.ExportSubjectPublicKeyInfoPem(),
        };
        var fixture = await CatalogueAdminFixture.StartAsync(database, settings);
        // The database judges provider credentials by its own clock; keep it on the host's fixed clock, as production
        // keeps both on the wall clock, so reporting routes answer as they would there.
        AccessAttentionTests.SetCredentialTime(fixture.Superuser, fixture.Clock.GetUtcNow());
        fixture.Clock.Advanced += now => AccessAttentionTests.SetCredentialTime(fixture.Superuser, now);
        var sessions = new Dictionary<string, WireContractCallers.ProviderSession>(StringComparer.Ordinal);
        using (var owner = await fixture.SignInOwnerAsync())
        {
            var seed = await fixture.EnrollOperatorAsync(owner);
            await CatalogueAdminFixture.GrantAsync(owner, AuditHistoryTests.Invitee, OperatorGrants);
            using var provider = await fixture.SignInOperatorAsync(seed);
            sessions[RouteBadInputCases.ProviderOperator] = await SessionAsync(provider);
        }

        // The owner signs in last, so its session is the newest and neither is evicted by the other.
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var current = await fixture.SignInOwnerAsync();
#pragma warning restore CA2000
        sessions[RouteBadInputCases.ProviderOwner] = await SessionAsync(current);
        var client = AuditHistoryTests.RawClient(fixture.Api);
        return new ContractHost(fixture, client, delegationKey, current,
            new WireContractCallers(client, sessions, delegationKey, fixture.Clock));
    }

    private static async Task<WireContractCallers.ProviderSession> SessionAsync(SessionRefreshCookieBrowser browser) =>
        new(browser.SnapshotCookies(), (await CatalogueAdminFixture.ProofAsync(browser))!);

    private sealed record ContractHost(CatalogueAdminFixture Fixture, HttpClient Client, RSA DelegationKey,
        SessionRefreshCookieBrowser Owner, WireContractCallers Callers) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Owner.Dispose();
            Client.Dispose();
            DelegationKey.Dispose();
            await Fixture.DisposeAsync();
        }
    }
}
