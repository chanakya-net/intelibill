namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class BillingMemberDescriptorsResult
{
    public Guid? MemberId { get; set; }
    public int? Role { get; set; }
    public int? Revision { get; set; }
    public bool? IsCurrent { get; set; }
    public string? Reference { get; set; }
    public string? DisplayName { get; set; }
}
