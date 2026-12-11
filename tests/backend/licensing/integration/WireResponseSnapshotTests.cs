using System.Net;
using System.Text;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class WireResponseSnapshotTests
{
    [Fact]
    public void Identifiers_trace_ids_and_cookie_values_are_replaced_but_shape_is_kept()
    {
        const string first = "6f9619ff-8b86-d011-b42d-00cf4fc964ff";
        const string second = "0e984725-c51c-4bf4-9960-e1c80e27aba0";
        using var response = new HttpResponseMessage(HttpStatusCode.Created);
        response.Headers.Location = new Uri($"/items/{first}", UriKind.Relative);
        response.Headers.Add("Set-Cookie", "session=abc123; path=/; secure; samesite=strict; httponly");
        var body = $$"""{"id":"{{first}}","Other":"{{second}}","again":"{{first}}","traceId":"00-abc","n":null,"e":"Active"}""";

        var snapshot = new WireResponseSnapshot().Capture(response, []);

        Assert.Equal(
            """
            {"status":201,"headers":{"location":"/items/{guid1}",\
            "set-cookie":"session={value}; path=/; secure; samesite=strict; httponly"},"body":null}
            """.Replace("\\\n", "", StringComparison.Ordinal),
            snapshot.ToJsonString());
        using var json = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        var withBody = new WireResponseSnapshot().Capture(json, Encoding.UTF8.GetBytes(body));
        Assert.Equal(
            """{"id":"{guid1}","Other":"{guid2}","again":"{guid1}","traceId":"{traceId}","n":null,"e":"Active"}""",
            withBody["body"]!.ToJsonString());
    }

    [Fact]
    public void A_changed_answer_is_reported_with_both_versions()
    {
        var recorded = System.Text.Json.Nodes.JsonNode.Parse("""{"status":400}""");
        var actual = System.Text.Json.Nodes.JsonNode.Parse("""{"status":415}""");

        Assert.Null(WireContractFiles.Difference("same", recorded, recorded!.DeepClone()));
        Assert.Contains("415", WireContractFiles.Difference("changed", recorded, actual), StringComparison.Ordinal);
    }
}
