using ErrorOr;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Domain.Unit.Tests.Entities;

public sealed class ExpenseGstDetailTests
{
    private static readonly DateOnly BookingDate = new(2026, 4, 2);
    private static readonly DateTimeOffset CreatedAt = new(2026, 4, 2, 4, 0, 0, TimeSpan.Zero);
    private const string Gstin = "29ABCDE1234F1ZW";

    [Fact]
    public void ProjectExpense_ReversesFrozenAmountsWithoutReadingTheSupplierAgain()
    {
        var expense = CreateExpense(120m);
        var detail = Record(expense).Value;
        var original = GstInwardLineProjector.ForExpense(detail);
        var reversal = Assert.Single(GstInwardLineProjector.ForReversal(
            [original], new DateOnly(2026, 5, 1), new GstReturnMonth(202605), Guid.NewGuid(), CreatedAt.AddDays(30)));

        Assert.Equal(expense.Id, original.ExpenseId);
        Assert.Null(original.SupplierBillLineId);
        Assert.Null(original.Quantity);
        Assert.Equal("BILL42", original.DocNumberKey);
        Assert.Equal(120m, original.DocumentValue);
        Assert.Equal(expense.Id, reversal.ExpenseId);
        Assert.Equal(original.Id, reversal.ReversesLineId);
        Assert.Equal(-120m, reversal.DocumentValue);
        Assert.Equal(-9m, reversal.ItcCgst);
        Assert.Equal(-2m, reversal.ItcCess);
    }

    [Fact]
    public void Record_RefusesExpenseWithoutMatchingTaxInclusiveAmount()
    {
        Assert.Equal("Expense.GstAmountMismatch", Record(CreateExpense(118m)).FirstError.Code);
    }

    [Fact]
    public void Record_ReverseChargeExcludesCessAndGstFromExpenseAmount()
    {
        var detail = Record(CreateExpense(100m), Input() with { ReverseCharge = true }).Value;
        var row = GstInwardLineProjector.ForExpense(detail);

        Assert.Equal(100m, row.DocumentValue);
        Assert.Equal(9m, row.Cgst);
        Assert.Equal(2m, row.Cess);
    }

    [Fact]
    public void Record_RefusesAnAmountThatExceedsExpenseStoragePrecision()
    {
        var expense = CreateExpense(100_000_000m);
        var input = Input() with
        {
            SupplyClass = GstSupplyClass.Exempt,
            TaxableValue = expense.Amount,
            RatePercent = 0m,
            CessRatePercent = 0m,
            Tax = default,
        };

        Assert.Equal("Expense.GstAmountOutOfRange", Record(expense, input).FirstError.Code);
    }

    [Fact]
    public void Record_RefusesGstOnSupplierSettlement()
    {
        var expense = CreateExpense(120m, ExpenseTreatment.SupplierSettlement);

        Assert.Equal("Expense.GstNotAllowedForTreatment", Record(expense).FirstError.Code);
    }

    private static ErrorOr<ExpenseGstDetail> Record(Expense expense, ExpenseGstInput? input = null) =>
        ExpenseGstDetail.Record(expense, input ?? Input(), new GstReturnMonth(202604), CreatedAt);

    private static Expense CreateExpense(decimal amount, ExpenseTreatment treatment = ExpenseTreatment.Operating) =>
        Expense.Create(Guid.NewGuid(), Guid.NewGuid(), amount, "Supplier", null, BookingDate, Guid.NewGuid(), treatment);

    private static ExpenseGstInput Input() => new(
        null,
        "Supplier",
        Gstin,
        "29",
        SupplierRegistrationType.Regular,
        "Bill/042",
        new DateOnly(2026, 3, 31),
        "998313",
        TaxRegime.Regular,
        Gstin,
        "29",
        null,
        false,
        GstSupplyClass.Taxable,
        100m,
        18m,
        2m,
        new GstInwardTaxAmounts(0m, 9m, 9m, 2m),
        ItcEligibility.Eligible);
}
