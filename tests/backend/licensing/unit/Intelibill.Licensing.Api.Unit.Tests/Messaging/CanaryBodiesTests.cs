using System.Text;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

public sealed class CanaryBodiesTests
{
    private const string Secret = "nested-secret-canary";

    [Fact]
    public void The_canary_reaches_nested_objects_collection_elements_and_dictionary_entries()
    {
        var body = CanaryBodies.Create<Envelope>(Secret);

        Assert.Equal(Secret, body.Name);
        Assert.Equal(Secret, body.Child.Value);
        Assert.Equal(Secret, Assert.Single(body.Items).Value);
        Assert.Equal(Secret, Assert.Single(body.Array).Value);
        var entry = Assert.Single(body.Values);
        Assert.Equal(Secret, entry.Key);
        Assert.Equal(Secret, entry.Value.Value);
        Assert.Equal(Secret, Encoding.UTF8.GetString(body.Bytes));
    }

    [Fact]
    public void A_cycle_stops_without_skipping_sibling_objects()
    {
        var body = CanaryBodies.Create<Cycle>(Secret);

        Assert.Equal(Secret, body.Value);
        Assert.Null(body.Next);
        Assert.Equal(Secret, body.Child.Value);
    }

    private sealed record Envelope(
        string Name,
        Leaf Child,
        IReadOnlyList<Leaf> Items,
        Leaf[] Array,
        IReadOnlyDictionary<string, Leaf> Values,
        byte[] Bytes);

    private sealed record Leaf(string Value);

    private sealed record Cycle(string Value, Cycle? Next, Leaf Child);
}
