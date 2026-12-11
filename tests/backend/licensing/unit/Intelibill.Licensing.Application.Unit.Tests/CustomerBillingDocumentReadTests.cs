using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Unit.Tests;

/// <summary>
/// The customer billing document list and content read handlers against fake ports, so refusals are proven without
/// PostgreSQL. Database-backed reads stay in the licensing integration tests.
/// </summary>
public sealed class CustomerBillingDocumentReadTests
{
    private static readonly DateTimeOffset Instant = new(2027, 3, 10, 18, 29, 59, TimeSpan.Zero);

    [Fact]
    public async Task ContentFailsClosedWhenStoredBytesDoNotMatchRecordedHash()
    {
        var ids = new Ids();
        var pdf = Fixtures.Pdf();
        var tampered = pdf.ToArray();
        tampered[^2] = (byte)'X';
        var view = ids.View(pdf);
        var store = new FakeDocumentStore(new StoredBillingDocumentContent(view, tampered));
        var sut = CreateSut(store);

        var result = await sut.Content.Handle(
            new ReadCustomerBillingDocumentContentQuery(ids.Proof(), ids.Account, ids.Order, ids.Version), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("Billing.DocumentIntegrityFailed", result.FirstError.Code);
    }

    [Fact]
    public async Task ContentReturnsTheBytesWhenTheyMatchTheRecordedHash()
    {
        var ids = new Ids();
        var pdf = Fixtures.Pdf();
        var store = new FakeDocumentStore(new StoredBillingDocumentContent(ids.View(pdf), pdf));
        var sut = CreateSut(store);

        var result = await sut.Content.Handle(
            new ReadCustomerBillingDocumentContentQuery(ids.Proof(), ids.Account, ids.Order, ids.Version), CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(pdf, result.Value.Bytes);
    }

    [Fact]
    public async Task ContentOfAMissingVersionIsNotFound()
    {
        var ids = new Ids();
        var sut = CreateSut(new FakeDocumentStore(null));

        var result = await sut.Content.Handle(
            new ReadCustomerBillingDocumentContentQuery(ids.Proof(), ids.Account, ids.Order, ids.Version), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(BillingDocumentsV1.NotFound, result.FirstError.Code);
    }

    [Fact]
    public async Task ListRefusesAnInvalidCursorWithoutReadingAnyDocument()
    {
        var ids = new Ids();
        var store = new FakeDocumentStore(null);
        var sut = CreateSut(store);

        var result = await sut.List.Handle(
            new ListCustomerBillingDocumentsQuery(ids.Proof(), ids.Account, ids.Order, BeforeVersion: 1), CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("BillingDocument.Invalid", result.FirstError.Code);
        Assert.Equal(0, store.Reads);
    }

    private static Handlers CreateSut(FakeDocumentStore store) => new(
        new ListCustomerBillingDocumentsQueryHandler(new PassThroughDelegation(), new UnusedOrderStore(), store),
        new ReadCustomerBillingDocumentContentQueryHandler(new PassThroughDelegation(), new UnusedOrderStore(), store));

    /// <summary>The document list and the document content reads, over the same fake ports.</summary>
    private sealed record Handlers(
        ListCustomerBillingDocumentsQueryHandler List,
        ReadCustomerBillingDocumentContentQueryHandler Content);

    private sealed class Ids
    {
        public Guid Account { get; } = Guid.NewGuid();
        public Guid Order { get; } = Guid.NewGuid();
        public Guid Version { get; } = Guid.NewGuid();

        public BillingDocumentVersionView View(byte[] pdf) => new(
            Account, Order, Guid.NewGuid(), Version, 1, null,
            BillingDocumentsV1.AccountingInvoice, "fixture.pdf", BillingDocumentsV1.MediaType, pdf.Length,
            Fixtures.Hash(pdf), "Fixture Accounting", "FIXTURE-INV-114", DateOnly.FromDateTime(Instant.UtcDateTime),
            Guid.NewGuid(), Guid.NewGuid(), Instant, Instant);

        public VerifiedBillingDelegation Proof() => new(
            Guid.NewGuid(), Account, BillingDocumentsV1.Download, Guid.NewGuid(), Guid.NewGuid(), "fixture",
            Instant, Instant.AddMinutes(5), "GET", BillingDocumentsV1.ContentPath(Account, Order, Version),
            MerchantBillingDelegationV1.EmptyBodySha256);
    }
}
