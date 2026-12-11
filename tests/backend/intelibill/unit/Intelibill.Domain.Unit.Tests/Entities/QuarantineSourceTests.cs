using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

/// <summary>Held goods on a return or cancellation line name exactly their own original quarantine root.</summary>
public class QuarantineSourceTests
{
    private static readonly Guid ShopId = Guid.NewGuid();
    private static readonly Guid SaleId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 29);

    [Fact]
    public void ReturnLine_FreezesItsOwnRoot()
    {
        var batch = Batch(ShopId);
        var line = ReturnLine(quantity: 2m);
        var root = Root(batch, line, quantity: 2m);

        line.FreezeDisposition(root);

        Assert.Equal(root.Id, line.QuarantineChangeId);
        Assert.Equal(2m, line.QuarantinedQuantity);
        Assert.Equal("Expiry.Expired", line.DispositionReasonCode);
    }

    [Fact]
    public void ReturnLine_NamesItsReturnBeforeItIsSaved()
    {
        var line = ReturnLine(quantity: 2m);

        Assert.NotEqual(Guid.Empty, line.DispositionSourceId);
        Assert.Equal(line.SaleReturnId, line.DispositionSourceId);
    }

    [Fact]
    public void ReturnLine_CleanRestoration_RecordsNoHold()
    {
        var line = ReturnLine(quantity: 2m);

        line.FreezeDisposition(null);

        Assert.Null(line.QuarantineChangeId);
        Assert.Equal(0m, line.QuarantinedQuantity);
        Assert.Null(line.DispositionReasonCode);
    }

    [Fact]
    public void ReturnLine_RefusesAnotherLinesRoot()
    {
        var batch = Batch(ShopId);
        var line = ReturnLine(quantity: 2m);
        var other = ReturnLine(quantity: 2m);

        Assert.Throws<InvalidOperationException>(() => line.FreezeDisposition(Root(batch, other, quantity: 2m)));
    }

    [Fact]
    public void ReturnLine_RefusesAnotherShopsRoot()
    {
        var line = ReturnLine(quantity: 2m);
        var root = BatchDispositionChange.Quarantine(
            Batch(Guid.NewGuid()),
            (line.DispositionSourceKind, line.DispositionSourceId, line.Id),
            Guid.NewGuid(),
            2m,
            ("Expiry.Expired", ExpiryPolicy.Default),
            (Today, Guid.NewGuid(), Now));

        Assert.Throws<InvalidOperationException>(() => line.FreezeDisposition(root));
    }

    [Fact]
    public void ReturnLine_RefusesRootHoldingMoreThanTheLine()
    {
        var batch = Batch(ShopId);
        var line = ReturnLine(quantity: 2m);

        Assert.Throws<InvalidOperationException>(() => line.FreezeDisposition(Root(batch, line, quantity: 3m)));
    }

    [Fact]
    public void ReturnLine_RefusesAChildInsteadOfTheRoot()
    {
        var batch = Batch(ShopId);
        var line = ReturnLine(quantity: 2m);
        var child = BatchDispositionChange.Consume(Root(batch, line, quantity: 2m), "Release", 1m, "Released", null, null,
            Today, Guid.NewGuid(), Now);

        Assert.Throws<InvalidOperationException>(() => line.FreezeDisposition(child));
    }

    [Fact]
    public void ReturnLine_FreezesOnlyOnce()
    {
        var batch = Batch(ShopId);
        var line = ReturnLine(quantity: 2m);
        line.FreezeDisposition(Root(batch, line, quantity: 2m));

        Assert.Throws<InvalidOperationException>(() => line.FreezeDisposition(null));
    }

    [Fact]
    public void CancellationLine_FreezesItsOwnRootOnItsOwnBatch()
    {
        var batch = Batch(ShopId);
        var line = CancellationLine(batch.Id);
        var root = Root(batch, line, quantity: 2m);

        line.FreezeDisposition(root);

        Assert.Equal(root.Id, line.QuarantineChangeId);
        Assert.Equal(2m, line.QuarantinedQuantity);
    }

    [Fact]
    public void CancellationLine_RefusesARootOnAnotherBatch()
    {
        var line = CancellationLine(Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() => line.FreezeDisposition(Root(Batch(ShopId), line, quantity: 2m)));
    }

    [Fact]
    public void Consume_RefusesAChildAsItsRoot()
    {
        var batch = Batch(ShopId);
        var line = ReturnLine(quantity: 2m);
        var child = BatchDispositionChange.Consume(Root(batch, line, quantity: 2m), "Release", 1m, "Released", null, null,
            Today, Guid.NewGuid(), Now);

        Assert.Throws<InvalidOperationException>(() =>
            BatchDispositionChange.Consume(child, "Release", 1m, "Released", null, null, Today, Guid.NewGuid(), Now));
    }

    [Fact]
    public void Consume_CopiesItsRootsSourceCauseAndPolicy()
    {
        var batch = Batch(ShopId);
        var line = ReturnLine(quantity: 2m);
        var root = Root(batch, line, quantity: 2m);

        var child = BatchDispositionChange.Consume(root, "Release", 1m, "Released", null, null, Today, Guid.NewGuid(), Now);

        Assert.Equal(
            (root.Id, root.SourceKind, root.SourceId, root.SourceLineId, root.ReasonCode, root.PolicyJson, root.InventoryBatchId),
            (child.RootChangeId!.Value, child.SourceKind, child.SourceId, child.SourceLineId, child.ReasonCode, child.PolicyJson,
                child.InventoryBatchId));
    }

    private static BatchDispositionChange Root(InventoryBatch batch, IQuarantineSource line, decimal quantity) =>
        BatchDispositionChange.Quarantine(batch, (line.DispositionSourceKind, line.DispositionSourceId, line.Id), Guid.NewGuid(), quantity,
            ("Expiry.Expired", ExpiryPolicy.Default), (Today, Guid.NewGuid(), Now));

    private static InventoryBatch Batch(Guid shopId) =>
        InventoryBatch.Create(shopId, Guid.NewGuid(), "B-01", 10m, 50m, 80m, 70m, 0m, false, Today.AddDays(-1), null, null, Guid.NewGuid())
            .Value;

    private static SaleReturnItem ReturnLine(decimal quantity)
    {
        var line = new SaleReturnLineInput(ShopId, Guid.NewGuid(), quantity, SaleReturnCondition.Restockable, 80m, 100m, 18m, false,
            118m, 118m, 100m, 18m, null);
        var recorded = SaleReturn.Record(ShopId, SaleId, "RET-20261129-ABC123EF", Now, BusinessDay.InDefaultZone(Now), Guid.NewGuid(),
            null, 118m, 0m, 118m, ReturnPayoutDestination.Refund, 100m, 18m, 200m, 200m, [line]);
        Assert.False(recorded.IsError);
        return recorded.Value.Items.Single();
    }

    private static SaleCancellationLine CancellationLine(Guid batchId)
    {
        var seller = new InvoiceSeller("Seller", "Shop", "Address", "29", "Karnataka", null, TaxRegime.Unregistered);
        var buyer = new InvoiceBuyer("Buyer", null, null, null, null, null);
        var line = new SaleCancellationLineInput(ShopId, SaleId, Guid.NewGuid(), Guid.NewGuid(), batchId, Guid.NewGuid(), 2m, "Sugar",
            "KGS", 60m, 200m, 120m);
        var input = new SaleCancellationInput(ShopId, SaleId, Guid.NewGuid(), "operation", "mistaken entry", Now, Today, "Asia/Kolkata",
            "A/2627/000001", Today.AddDays(-1), 200m, 200m, 0m, 120m, 80m, Guid.NewGuid(), seller, buyer, true, true, [line]);
        return SaleCancellation.Record(input).Value.Lines.Single();
    }
}
