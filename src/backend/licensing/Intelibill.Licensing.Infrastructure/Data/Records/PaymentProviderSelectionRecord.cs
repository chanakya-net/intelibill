namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentProviderSelectionRecord
{
    public long Revision { get; set; }
    public string ProfileId { get; set; } = null!;
    public string Pin { get; set; } = null!;
    public string? PreviousPin { get; set; }
    public string Provenance { get; set; } = null!;
    public Guid? AdminId { get; set; }
    public Guid? SessionId { get; set; }
    public DateTimeOffset? MfaVerifiedAt { get; set; }
    public Guid? OperationKey { get; set; }
    public string? RequestHash { get; set; }
    public string Reason { get; set; } = null!;
    public DateTimeOffset SelectedAt { get; set; }
    public string? Receipt { get; set; }
}
