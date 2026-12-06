using Intelibill.Application.Features.Sales.Services.CreditNotes;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Services.CreditNotes;

public sealed class CreditNoteTimeLimitTests
{
    [Theory]
    [InlineData(2025, 2026, 11, 30)]
    [InlineData(2025, 2025, 4, 1)]
    [InlineData(2026, 2027, 11, 30)]
    public void Check_OnOrBeforeNovember30FollowingFiscalYear_Succeeds(int invoiceFyStart, int year, int month, int day)
    {
        var result = CreditNoteTimeLimit.Check(new DateOnly(year, month, day), invoiceFyStart);

        Assert.False(result.IsError);
    }

    [Theory]
    [InlineData(2025, 2026, 12, 1, "2026-11-30", "2025-26")]
    [InlineData(2026, 2027, 12, 1, "2027-11-30", "2026-27")]
    public void Check_AfterNovember30FollowingFiscalYear_RefusesWithTimeLimitExpiredAndMetadata(
        int invoiceFyStart,
        int year,
        int month,
        int day,
        string expectedLastIssueDate,
        string expectedInvoiceFy)
    {
        var result = CreditNoteTimeLimit.Check(new DateOnly(year, month, day), invoiceFyStart);

        Assert.True(result.IsError);
        Assert.Equal("GstCreditNote.TimeLimitExpired", result.FirstError.Code);
        Assert.NotNull(result.FirstError.Metadata);
        Assert.Equal(expectedLastIssueDate, result.FirstError.Metadata!["lastIssueDate"]);
        Assert.Equal(expectedInvoiceFy, result.FirstError.Metadata!["invoiceFiscalYear"]);
    }
}
