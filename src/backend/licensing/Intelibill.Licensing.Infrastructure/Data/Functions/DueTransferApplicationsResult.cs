namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class DueTransferApplicationsResult
{
    public Guid? SourceAccountId { get; set; }
    public Guid? DestinationAccountId { get; set; }
    public Guid? TransferId { get; set; }
}
