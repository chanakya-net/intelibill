using System.Text;
using System.Text.Json;
using Intelibill.Application.Common.Audit;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Common.Audit;

public sealed class AuditEventWriterTests
{
    private static readonly Guid ShopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset OccurredAt = new(2026, 12, 8, 10, 15, 2, 123, TimeSpan.Zero);

    private readonly IAuditFieldDropReporter _dropReporter = Substitute.For<IAuditFieldDropReporter>();

    [Fact]
    public void Write_ProducesVersion1NdjsonWithUuidV7AndCommercialValues()
    {
        var sut = CreateSut();
        var context = CreateContext();
        var staged = new StagedAuditEvent(
            ShopId,
            "Item.Updated",
            AuditCategory.Change,
            new AuditEntityRef("Item", "item-42"),
            Changes:
            [
                new AuditFieldChange("SalesPrice", AuditEventWriter.FormatDecimal(100.00m), AuditEventWriter.FormatDecimal(90.00m)),
                new AuditFieldChange("TaxRatePercent", "12", "18"),
            ],
            Summary: new Dictionary<string, string?>
            {
                ["documentNumber"] = "INV/26-27/000123",
                ["total"] = "1180.00",
            },
            Context: new Dictionary<string, string?>
            {
                ["exportKind"] = "Gstr1",
            });

        var result = sut.Write(staged, context, OccurredAt);

        Assert.Equal(ShopId, result.ShopId);
        Assert.Equal(OccurredAt, result.OccurredAt);
        Assert.Equal(0, result.DroppedFieldCount);
        Assert.Equal(7, result.EventId.Version);
        Assert.DoesNotContain('\n', result.PayloadJson);
        Assert.DoesNotContain('\r', result.PayloadJson);

        using var doc = JsonDocument.Parse(result.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("v").GetInt32());
        Assert.Equal(result.EventId.ToString("D"), root.GetProperty("id").GetString());
        Assert.Equal(ShopId.ToString("D"), root.GetProperty("shopId").GetString());
        Assert.Equal("Item.Updated", root.GetProperty("action").GetString());
        Assert.Equal("Change", root.GetProperty("category").GetString());
        Assert.Equal("4bf92f3577b34da6a3ce929d0e0e4736", root.GetProperty("traceId").GetString());
        Assert.Equal("User", root.GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal(UserId.ToString("D"), root.GetProperty("actor").GetProperty("userId").GetString());
        Assert.Equal("Manager", root.GetProperty("actor").GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("actor").GetProperty("deviceId").ValueKind);
        Assert.Equal("Item", root.GetProperty("entity").GetProperty("type").GetString());
        Assert.Equal("item-42", root.GetProperty("entity").GetProperty("id").GetString());
        Assert.False(root.TryGetProperty("truncated", out _));

        var firstChange = root.GetProperty("changes")[0];
        Assert.Equal("SalesPrice", firstChange.GetProperty("field").GetString());
        Assert.Equal("100.00", firstChange.GetProperty("from").GetString());
        Assert.Equal("90.00", firstChange.GetProperty("to").GetString());
    }

    [Fact]
    public void Write_RecordsPersonalFieldsAsChangedOnlyAndDropsCredentialFields()
    {
        var sut = CreateSut();
        var context = CreateContext();
        var staged = new StagedAuditEvent(
            ShopId,
            "Customer.Updated",
            AuditCategory.Change,
            new AuditEntityRef("Customer", "cust-1"),
            Changes:
            [
                new AuditFieldChange("Phone", "9876543210", "9123456789"),
                new AuditFieldChange("Email", "old@example.com", "new@example.com"),
                new AuditFieldChange("BankAccountNumber", "1234567890", "0987654321"),
                new AuditFieldChange("Address", "123 Old Street", "456 New Street"),
                new AuditFieldChange("Name", "Alice", "Bob"),
                new AuditFieldChange("PasswordHash", "oldhash", "newhash"),
                new AuditFieldChange("AccessToken", "tok1", "tok2"),
                new AuditFieldChange("CreditLimit", "5000", "10000"),
            ],
            Summary: new Dictionary<string, string?>
            {
                ["apiKey"] = "super-secret",
                ["phoneNumber"] = "9876543210",
                ["creditMode"] = "Enforced",
            },
            Context: new Dictionary<string, string?>
            {
                ["resetLink"] = "https://reset.invalid/token",
                ["exportKind"] = "Sales",
            });

        var result = sut.Write(staged, context, OccurredAt);

        Assert.DoesNotContain("9876543210", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("old@example.com", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("1234567890", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("123 Old Street", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret", result.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("reset.invalid", result.PayloadJson, StringComparison.Ordinal);

        Assert.True(result.DroppedFieldCount >= 4);
        _dropReporter.Received(1).RecordFieldsDropped(result.DroppedFieldCount);

        using var doc = JsonDocument.Parse(result.PayloadJson);
        var changes = doc.RootElement.GetProperty("changes");
        var phoneChange = changes.EnumerateArray().Single(c => c.GetProperty("field").GetString() == "Phone");
        Assert.True(phoneChange.GetProperty("changed").GetBoolean());
        Assert.False(phoneChange.TryGetProperty("from", out _));
        Assert.False(phoneChange.TryGetProperty("to", out _));

        var creditChange = changes.EnumerateArray().Single(c => c.GetProperty("field").GetString() == "CreditLimit");
        Assert.Equal("5000", creditChange.GetProperty("from").GetString());
        Assert.Equal("10000", creditChange.GetProperty("to").GetString());
    }

    [Fact]
    public void TruncateUtf8_CutsMultiByteAndSurrogateCharactersOnRuneBoundaries()
    {
        // Devanagari character 'अ' is 3 UTF-8 bytes; emoji '🧾' is 4 UTF-8 bytes (2 UTF-16 chars).
        var hindi = new string('अ', 100); // 300 UTF-8 bytes
        var truncatedHindi = AuditEventWriter.TruncateUtf8(hindi, 256);
        Assert.True(Encoding.UTF8.GetByteCount(truncatedHindi) <= 256);
        Assert.Equal(85 * 3, Encoding.UTF8.GetByteCount(truncatedHindi));

        var emojis = string.Concat(Enumerable.Repeat("🧾", 80)); // 320 UTF-8 bytes
        var truncatedEmojis = AuditEventWriter.TruncateUtf8(emojis, 256);
        Assert.Equal(256, Encoding.UTF8.GetByteCount(truncatedEmojis));
        Assert.All(truncatedEmojis.EnumerateRunes(), rune => Assert.Equal(0x1F9FE, rune.Value));
    }

    [Fact]
    public void Write_EnforcesMaxChangesAndTotalByteTruncationOrder()
    {
        var sut = CreateSut();
        var context = CreateContext();

        // 40 changes -> capped at 32 with truncated: true.
        var manyChanges = Enumerable.Range(1, 40)
            .Select(i => new AuditFieldChange($"Field{i}", "a", "b"))
            .ToArray();

        var cappedResult = sut.Write(
            new StagedAuditEvent(ShopId, "Item.Updated", AuditCategory.Change, new AuditEntityRef("Item", "1"), Changes: manyChanges),
            context,
            OccurredAt);

        using (var doc = JsonDocument.Parse(cappedResult.PayloadJson))
        {
            Assert.Equal(AuditEventWriter.MaxChanges, doc.RootElement.GetProperty("changes").GetArrayLength());
            Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
        }

        // Oversized event (> 16,384 bytes): drops changes first, then summary.
        var hugeSummary = Enumerable.Range(1, 70)
            .ToDictionary(i => $"metric_{i:D2}", _ => new string('x', 240))
            .ToDictionary(pair => pair.Key, pair => (string?)pair.Value);

        var oversizedChanges = Enumerable.Range(1, 32)
            .Select(i => new AuditFieldChange($"Price{i}", new string('1', 200), new string('2', 200)))
            .ToArray();

        var hugeResult = sut.Write(
            new StagedAuditEvent(
                ShopId,
                "Sale.Recorded",
                AuditCategory.Fact,
                new AuditEntityRef("Sale", "sale-1"),
                Changes: oversizedChanges,
                Summary: hugeSummary,
                Context: new Dictionary<string, string?> { ["exportKind"] = "Sales" }),
            context,
            OccurredAt);

        Assert.True(Encoding.UTF8.GetByteCount(hugeResult.PayloadJson) <= AuditEventWriter.MaxEventBytes);
        using (var doc = JsonDocument.Parse(hugeResult.PayloadJson))
        {
            Assert.False(doc.RootElement.TryGetProperty("changes", out _));
            Assert.False(doc.RootElement.TryGetProperty("summary", out _));
            Assert.True(doc.RootElement.TryGetProperty("context", out _));
            Assert.True(doc.RootElement.GetProperty("truncated").GetBoolean());
        }
    }

    [Fact]
    public void Deduplicator_RemovesDuplicateEventIdsPreservingFirstSeenOrder()
    {
        var sut = new AuditEventDeduplicator();
        var id1 = Guid.CreateVersion7(OccurredAt);
        var id2 = Guid.CreateVersion7(OccurredAt.AddSeconds(1));

        var lines = new[]
        {
            $$"""{"v":1,"id":"{{id1:D}}","action":"ExportJob.Requested"}""",
            $$"""{"v":1,"id":"{{id2:D}}","action":"ExportJob.FileDownloaded"}""",
            $$"""{"v":1,"id":"{{id1:D}}","action":"ExportJob.Requested"}""",
            "   ",
        };

        var deduped = sut.DeduplicateLines(lines);

        Assert.Equal(2, deduped.Count);
        Assert.Contains(id1.ToString("D"), deduped[0], StringComparison.Ordinal);
        Assert.Contains(id2.ToString("D"), deduped[1], StringComparison.Ordinal);
    }

    private AuditEventWriter CreateSut() => new(_dropReporter);

    private static IAuditContext CreateContext()
    {
        var context = Substitute.For<IAuditContext>();
        context.ActorKind.Returns(AuditActorKind.User);
        context.UserId.Returns(UserId);
        context.ActiveShopId.Returns(ShopId);
        context.Role.Returns("Manager");
        context.TraceId.Returns("4bf92f3577b34da6a3ce929d0e0e4736");
        context.ResolveActor(Arg.Any<AuditActor?>())
            .Returns(call => call.ArgAt<AuditActor?>(0)
                ?? new AuditActor(AuditActorKind.User, UserId, "Manager", null));
        return context;
    }
}
