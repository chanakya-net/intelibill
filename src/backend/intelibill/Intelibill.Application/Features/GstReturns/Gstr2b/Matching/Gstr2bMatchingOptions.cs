namespace Intelibill.Application.Features.GstReturns.Gstr2b.Matching;

public sealed class Gstr2bMatchingOptions
{
    public const string SectionName = "GstReturns:Gstr2b";

    public decimal AmountTolerance { get; init; } = 1m;
    public int DateToleranceDays { get; init; }
}
