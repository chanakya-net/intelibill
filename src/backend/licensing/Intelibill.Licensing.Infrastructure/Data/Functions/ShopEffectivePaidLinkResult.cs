namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ShopEffectivePaidLinkResult
{
    public Guid? TermId { get; set; }
    public DateTimeOffset? CoverageFrom { get; set; }
    public DateTimeOffset? CoverageEndsAt { get; set; }
    public Guid? SlotAssignmentId { get; set; }
    public Guid? HandoffId { get; set; }
    public long? HandoffGeneration { get; set; }
    public bool? IsReleased { get; set; }
}
