namespace Intelibill.Infrastructure.Services.Posting;

internal sealed partial class PostingPeriodPolicy
{
    private sealed class PeriodRow
    {
        public Guid Id { get; set; }

        public int State { get; set; }
    }

    private sealed class FiledPeriodRow
    {
        public int ReturnType { get; set; }

        public DateOnly PeriodStart { get; set; }

        public DateOnly PeriodEnd { get; set; }
    }

}
