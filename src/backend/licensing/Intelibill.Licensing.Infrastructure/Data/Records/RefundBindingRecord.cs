namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundBindingRecord
{
    public Guid ReservationId { get; set; }
    public string ProviderId { get; set; } = null!;
    public string ProviderAccountId { get; set; } = null!;
    public string Environment { get; set; } = null!;
    public string Reference { get; set; } = null!;
}
