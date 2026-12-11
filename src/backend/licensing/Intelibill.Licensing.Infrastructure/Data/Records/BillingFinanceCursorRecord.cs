namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingFinanceCursorRecord
{
    public bool Singleton { get; set; }
    public long Revision { get; set; }
}
