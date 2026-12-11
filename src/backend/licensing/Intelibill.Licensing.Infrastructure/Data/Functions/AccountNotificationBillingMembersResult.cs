namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class AccountNotificationBillingMembersResult
{
    public Guid? Id { get; set; }
    public Guid? MerchantUserId { get; set; }
    public int? Role { get; set; }
    public int? Revision { get; set; }
}
