using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.Expenses.Commands.CorrectExpense;
using Intelibill.Application.Features.Expenses.Commands.RecordExpense;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Unit.Tests.Features.Expenses;

public sealed class ExpenseIntentHashTests
{
    [Fact]
    public void RecordWithoutGstKeepsTheExistingOperationPayload()
    {
        var command = new RecordExpenseCommand(
            Guid.NewGuid(), Guid.NewGuid(), " Rent ", 200.00m, " Landlord ", " ", new DateOnly(2026, 4, 10));
        var previousHash = FinancialOperationHasher.Compute(new
        {
            command.UserId,
            CategoryName = "Rent",
            Amount = 200m,
            PaidTo = "Landlord",
            Description = (string?)null,
            command.ExpenseDate,
            command.Treatment,
            command.Till,
            command.TenderLine,
            command.SettlementEvidence,
        });

        Assert.Equal(previousHash, RecordExpenseCommandHandler.ComputeRequestHash(command));
    }

    [Fact]
    public void CorrectWithoutGstKeepsTheExistingOperationPayload()
    {
        var command = new CorrectExpenseCommand(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), " Rent ", 300.00m, " Landlord ", " Changed ", new DateOnly(2026, 4, 10));
        var previousHash = FinancialOperationHasher.Compute(new
        {
            command.UserId,
            command.OriginalExpenseId,
            CategoryName = "Rent",
            Amount = 300m,
            PaidTo = "Landlord",
            Description = "Changed",
            command.ExpenseDate,
            command.Treatment,
            command.Till,
            command.SettlementEvidence,
        });

        Assert.Equal(previousHash, CorrectExpenseCommandHandler.ComputeRequestHash(command));
    }

    [Fact]
    public void CorrectWithGstTreatsAnEditedDocumentReferenceAsDifferentIntent()
    {
        var date = new DateOnly(2026, 4, 10);
        var request = new ExpenseGstRequest("IN-42", date, "998313", false, GstSupplyClass.Taxable, 100m, 18m, ItcEligibility.Eligible);
        var command = new CorrectExpenseCommand(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Rent", 118m, "Landlord", null, date, Gst: request);
        var amended = command with { Gst = request with { BillNumber = "IN-43" } };

        Assert.NotEqual(
            CorrectExpenseCommandHandler.ComputeRequestHash(command),
            CorrectExpenseCommandHandler.ComputeRequestHash(amended));
    }
}
