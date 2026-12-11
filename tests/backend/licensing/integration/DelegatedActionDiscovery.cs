using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Finds, when recording, the delegation action each merchant-delegated route binds, by trying every action the
/// contracts declare until the route stops answering <c>Billing.DelegationInvalid</c>. The action found is stored
/// in the recorded requests, so the replay signs exactly what the merchant API would.
/// </summary>
internal static partial class DelegatedActionDiscovery
{
    private const string Invalid = "Billing.DelegationInvalid";

    /// <summary>
    /// Gives each added delegated case the action its route already records, or else the action found by probing
    /// the route's well-formed case.
    /// </summary>
    internal static async Task AssignAsync(WireContractCallers callers, IEnumerable<JsonObject> added,
        IEnumerable<JsonObject> all)
    {
        var delegated = all.Where(item => item["caller"]!.GetValue<string>() == RouteBadInputCases.MerchantDelegation)
            .ToLookup(item => item["route"]!.GetValue<string>(), StringComparer.Ordinal);
        var routes = added.Where(item => item["caller"]!.GetValue<string>() == RouteBadInputCases.MerchantDelegation)
            .GroupBy(item => item["route"]!.GetValue<string>(), StringComparer.Ordinal);
        foreach (var route in routes)
        {
            var action = delegated[route.Key].Select(item => item["request"]!["action"]?.GetValue<string>())
                .FirstOrDefault(value => value is not null);
            var probe = route.FirstOrDefault(item => item["case"]!.GetValue<string>() == RouteBadInputCases.WellFormed);
            if (action is null && probe is not null)
            {
                action = await FindAsync(callers, probe["request"]!.AsObject());
            }

            if (action is null)
            {
                continue;
            }

            foreach (var item in route)
            {
                item["request"]!["action"] = action;
            }
        }
    }

    private static async Task<string?> FindAsync(WireContractCallers callers, JsonObject request)
    {
        foreach (var action in Candidates)
        {
            var attempt = request.DeepClone().AsObject();
            attempt["action"] = action;
            using var response = await callers.SendAsync(attempt, RouteBadInputCases.MerchantDelegation);
            if (response.StatusCode != HttpStatusCode.Unauthorized || await CodeAsync(response) != Invalid)
            {
                return action;
            }
        }

        return null;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        if (text.Length == 0)
        {
            return null;
        }

        using var body = JsonDocument.Parse(text);
        return body.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static readonly string[] Candidates = typeof(MerchantBillingDelegationV1).Assembly.GetTypes()
        .Where(type => type.Namespace == typeof(MerchantBillingDelegationV1).Namespace)
        .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => (string)field.GetRawConstantValue()!)
        .Where(value => ActionPattern().IsMatch(value))
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray();

    [GeneratedRegex(@"\A[a-z]+(\.[a-z0-9-]+)+\z")]
    private static partial Regex ActionPattern();
}
