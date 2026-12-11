using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

public sealed record StoredOwnerConsent(Guid ActorId, string Reference, string DisplayName, DateTimeOffset ConsentedAt,
    Guid MembershipId, long OwnerVersion)
{
    public ReopeningConsentV1 ToContract() => new(Reference, DisplayName, ConsentedAt);
}
