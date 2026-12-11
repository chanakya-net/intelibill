using System.Text.Json;
using Intelibill.Licensing.Application.Reporting;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class MoneyReportingTests
{
    private static readonly (string Section, string Fields)[] SummarySections =
    [
        ("verifiedGross", "totalFields"), ("confirmedRefunds", "totalFields"), ("netConfirmed", "netFields"),
        ("bankSettlement", "settlementFields"), ("unpaidOrders", "unpaidFields"), ("forecast", "forecastFields"),
    ];

    /// <summary>The pinned v1 sample names exactly the contract's fields, so the admin fixtures share one shape.</summary>
    [Fact]
    public void ContractSampleMatchesPinnedFields()
    {
        using var contract = OpenContract();
        AssertContractShape(contract.RootElement.GetProperty("sample"));
    }

    /// <summary>
    /// Widened per-status sums stay exact beyond a 64-bit integer, including unpaid groups that are each
    /// representable but overflow together, and serialize as invariant integer paise.
    /// </summary>
    [Fact]
    public void SummaryKeepsTotalsBeyondInt64Exact()
    {
        var max = (decimal)long.MaxValue;
        var summary = ReadMoneyReportQueryHandler.Summarize([
            new("Order", "Expired", 1, max), new("Order", "Open", 2, max), new("Receipt", "Verified", 3, max * 2),
            new("Refund", "Confirmed", 1, 5), new("Refund", "Unknown", 1, max)]);
        Assert.Equal("18446744073709551614", summary.VerifiedGross.AmountPaise);
        Assert.Equal("18446744073709551609", summary.NetConfirmed.AmountPaise);
        Assert.Equal("18446744073709551614", summary.UnpaidOrders.AmountPaise);
        Assert.Equal("9223372036854775807", summary.Forecast.AmountPaise);
        Assert.Equal("9223372036854775807", Assert.Single(summary.UncertainRefunds).AmountPaise);
        Assert.Equal("-5", ReadMoneyReportQueryHandler.Summarize([new("Refund", "Confirmed", 1, 5)]).NetConfirmed.AmountPaise);
    }

    /// <summary>A real response and the contract sample name the same fields at every level.</summary>
    internal static void AssertContractShape(JsonElement report)
    {
        AssertNames(report, "reportFields");
        var summary = report.GetProperty("summary");
        AssertNames(summary, "summaryFields");
        foreach (var (section, fields) in SummarySections)
        {
            AssertNames(summary.GetProperty(section), fields);
        }

        foreach (var total in summary.GetProperty("uncertainRefunds").EnumerateArray()
                     .Concat(summary.GetProperty("unpaidOrders").GetProperty("byStatus").EnumerateArray()))
        {
            AssertNames(total, "statusTotalFields");
        }

        foreach (var item in report.GetProperty("items").EnumerateArray())
        {
            AssertNames(item, "itemFields");
        }

        using var contract = OpenContract();
        var pinned = contract.RootElement.GetProperty("settlement");
        var settlement = summary.GetProperty("bankSettlement");
        Assert.Equal(pinned.GetProperty("status").GetString(), settlement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, settlement.GetProperty("amountPaise").ValueKind);
        Assert.Equal(pinned.GetProperty("reason").GetString(), settlement.GetProperty("reason").GetString());
        Assert.Equal(contract.RootElement.GetProperty("forecastBasis").GetString(),
            summary.GetProperty("forecast").GetProperty("basis").GetString());
    }

    private static void AssertNames(JsonElement body, string name)
    {
        using var contract = OpenContract();
        var expected = contract.RootElement.GetProperty(name).EnumerateArray().Select(item => item.GetString()!).Order();
        Assert.Equal(expected, body.EnumerateObject().Select(field => field.Name).Order());
    }

    private static JsonDocument OpenContract() => JsonDocument.Parse(File.ReadAllText(Path.Combine(ProjectPaths.Root,
        "tests/contracts/licensing/billing-money-report-v1.json")));
}
