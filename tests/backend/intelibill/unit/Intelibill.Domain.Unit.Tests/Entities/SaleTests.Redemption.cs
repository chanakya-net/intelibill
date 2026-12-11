using System.Reflection;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public partial class SaleTests
{
    [Fact]
    public void Record_WithCreditNoteApplied_TotalSplitValidatesWhenSumMatches()
    {
        var shopId = Guid.NewGuid();
        SaleLineInput[] lines =
        [
            new SaleLineInput(
                shopId, SaleLineType.Goods, ItemId: Guid.NewGuid(), InventoryBatchId: Guid.NewGuid(),
                ServiceId: null, LineName: "Sugar", LineCode: "BC-001", Quantity: 2m, CostPrice: 80m,
                SalesPrice: 100m, Mrp: 120m, TaxRatePercent: 18m, IsPriceIncludingTax: false, HasPriceMismatch: false),
        ];

        // total = 2*100*(1+0.18) = 236; paid=136, due=0, creditNoteApplied=100 => 136+0+100=236
        var result = Sale.Record(
            shopId, Guid.NewGuid(), $"sale-{Guid.NewGuid():N}", "HASH-CREDIT",
            "INV-20260614-CRED0001", lines, null, null, null,
            PaymentMethod.Cash,
            136m,
            0m,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow),
            creditNoteAppliedAmount: 100m);

        Assert.False(result.IsError);
        Assert.Equal(100m, result.Value.CreditNoteAppliedAmount);
    }

    [Fact]
    public void Record_WithCreditNoteApplied_WhenSumMismatches_ReturnsMismatchError()
    {
        var shopId = Guid.NewGuid();
        SaleLineInput[] lines =
        [
            new SaleLineInput(
                shopId, SaleLineType.Goods, ItemId: Guid.NewGuid(), InventoryBatchId: Guid.NewGuid(),
                ServiceId: null, LineName: "Sugar", LineCode: "BC-001", Quantity: 2m, CostPrice: 80m,
                SalesPrice: 100m, Mrp: 120m, TaxRatePercent: 18m, IsPriceIncludingTax: false, HasPriceMismatch: false),
        ];

        // total = 236; paid=136, due=0, creditNoteApplied=50 => 136+0+50=186 != 236
        var result = Sale.Record(
            shopId, Guid.NewGuid(), $"sale-{Guid.NewGuid():N}", "HASH-CREDIT-BAD",
            "INV-20260614-CRED0002", lines, null, null, null,
            PaymentMethod.Cash,
            136m,
            0m,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow),
            creditNoteAppliedAmount: 50m);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.PaidAndDueAmountMismatch.Code, result.FirstError.Code);
    }

    [Fact]
    public void Record_WhenCreditNoteAppliedAmountIsNegative_ReturnsInvalidError()
    {
        var shopId = Guid.NewGuid();
        var line = new SaleLineInput(
            shopId,
            SaleLineType.Goods,
            ItemId: Guid.NewGuid(),
            InventoryBatchId: Guid.NewGuid(),
            ServiceId: null,
            LineName: "Sugar",
            LineCode: "BC-001",
            Quantity: 2m,
            CostPrice: 80m,
            SalesPrice: 100m,
            Mrp: 120m,
            TaxRatePercent: 18m,
            IsPriceIncludingTax: false,
            HasPriceMismatch: false);

        var result = Sale.Record(
            shopId,
            Guid.NewGuid(),
            $"sale-{Guid.NewGuid():N}",
            "HASH-CREDIT-NEG",
            "INV-20260614-CRED0003",
            [line],
            null,
            null,
            null,
            PaymentMethod.Cash,
            256m,
            0m,
            DateTimeOffset.UtcNow,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(DateTimeOffset.UtcNow),
            creditNoteAppliedAmount: -20m);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Sale.CreditNoteAppliedAmountInvalid.Code, result.FirstError.Code);
    }

    [Fact]
    public void Create_IsNotPublic()
    {
        var method = typeof(Sale).GetMethod("Create", BindingFlags.Public | BindingFlags.Static);

        Assert.Null(method);
    }

    [Fact]
    public void Record_IsPublic()
    {
        var method = typeof(Sale).GetMethod(nameof(Sale.Record), BindingFlags.Public | BindingFlags.Static);

        Assert.NotNull(method);
    }

    [Fact]
    public void Create_WithTaxedItemDiscount_TotalBeforeDiscountEqualsUndiscountedPrice()
    {
        var shopId = Guid.NewGuid();
        var soldAt = DateTimeOffset.UtcNow;
        SaleLineInput[] lines =
        [
            new SaleLineInput(
                shopId,
                SaleLineType.Goods,
                ItemId: Guid.NewGuid(),
                InventoryBatchId: Guid.NewGuid(),
                ServiceId: null,
                LineName: "Coffee",
                LineCode: "BC-COFFEE",
                Quantity: 2.5m,
                CostPrice: 150m,
                SalesPrice: 236m,
                Mrp: 250m,
                TaxRatePercent: 18m,
                IsPriceIncludingTax: true,
                HasPriceMismatch: false,
                PreTaxAmountBeforeDiscount: 500m,
                ItemDiscountAmount: 50m,
                SaleDiscountAmount: 0m,
                TaxableAmount: 450m,
                TaxAmount: 81m,
                TotalAmount: 531m),
            new SaleLineInput(
                shopId,
                SaleLineType.Goods,
                ItemId: Guid.NewGuid(),
                InventoryBatchId: Guid.NewGuid(),
                ServiceId: null,
                LineName: "Lentils",
                LineCode: "BC-LENTILS",
                Quantity: 3m,
                CostPrice: 80m,
                SalesPrice: 120m,
                Mrp: 150m,
                TaxRatePercent: 5m,
                IsPriceIncludingTax: false,
                HasPriceMismatch: false,
                PreTaxAmountBeforeDiscount: 360m,
                ItemDiscountAmount: 0m,
                SaleDiscountAmount: 0m,
                TaxableAmount: 360m,
                TaxAmount: 18m,
                TotalAmount: 378m),
        ];

        var result = Sale.Record(
            shopId,
            Guid.NewGuid(),
            $"sale-{Guid.NewGuid():N}",
            "HASH-AUDIT-BASKET",
            "INV-20260615-AUDIT001",
            lines,
            null,
            null,
            null,
            PaymentMethod.Cash,
            paidAmount: 909m,
            dueAmount: 0m,
            soldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(soldAt));

        Assert.False(result.IsError);
        var sale = result.Value;
        Assert.Equal(860m, sale.SubtotalBeforeDiscount);
        Assert.Equal(968m, sale.TotalBeforeDiscount);
        Assert.Equal(50m, sale.TotalDiscountAmount);
        Assert.Equal(99m, sale.TotalTaxAmount);
        Assert.Equal(909m, sale.TotalAmount);
    }

    [Fact]
    public void Create_WithDiscountOnZeroRatedLine_TotalBeforeDiscountHasNoTaxTerm()
    {
        var shopId = Guid.NewGuid();
        var soldAt = DateTimeOffset.UtcNow;
        SaleLineInput[] lines =
        [
            new SaleLineInput(
                shopId,
                SaleLineType.Goods,
                ItemId: Guid.NewGuid(),
                InventoryBatchId: Guid.NewGuid(),
                ServiceId: null,
                LineName: "Zero-rated staples",
                LineCode: "BC-ZERO",
                Quantity: 2m,
                CostPrice: 30m,
                SalesPrice: 50m,
                Mrp: 55m,
                TaxRatePercent: 0m,
                IsPriceIncludingTax: false,
                HasPriceMismatch: false,
                PreTaxAmountBeforeDiscount: 100m,
                ItemDiscountAmount: 10m,
                SaleDiscountAmount: 0m,
                TaxableAmount: 90m,
                TaxAmount: 0m,
                TotalAmount: 90m),
        ];

        var result = Sale.Record(
            shopId,
            Guid.NewGuid(),
            $"sale-{Guid.NewGuid():N}",
            "HASH-ZERO-RATED",
            "INV-20260615-ZERO001",
            lines,
            null,
            null,
            null,
            PaymentMethod.Cash,
            paidAmount: 90m,
            dueAmount: 0m,
            soldAt,
            global::Intelibill.Domain.ValueObjects.BusinessDay.InDefaultZone(soldAt));

        Assert.False(result.IsError);
        var sale = result.Value;
        Assert.Equal(100m, sale.SubtotalBeforeDiscount);
        Assert.Equal(100m, sale.TotalBeforeDiscount);
        Assert.Equal(10m, sale.TotalDiscountAmount);
        Assert.Equal(0m, sale.TotalTaxAmount);
        Assert.Equal(90m, sale.TotalAmount);
    }
}
