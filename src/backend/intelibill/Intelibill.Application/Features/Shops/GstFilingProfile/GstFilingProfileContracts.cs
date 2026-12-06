using Intelibill.Application.Common.Security;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;

namespace Intelibill.Application.Features.Shops.GstFilingProfile;

public sealed record GstFilingProfileDto(
    Guid ShopId,
    DateOnly? RegistrationDate,
    int LatestRevision,
    GstFilingProfileRevisionDto? InForceToday,
    IReadOnlyList<GstFilingProfileRevisionDto> Revisions);

public sealed record GstFilingProfileRevisionDto(
    int Revision,
    DateOnly EffectiveFrom,
    GstFilingFrequency FilingFrequency,
    AggregateTurnoverBand TurnoverBand,
    string DeclaredBy,
    DateTimeOffset DeclaredAt,
    string Reason);

public sealed record GetGstFilingProfileQuery(
    Guid ShopId,
    Guid ActorUserId,
    Guid? ActiveShopId);

public sealed record DeclareGstFilingProfileCommand(
    Guid UserId,
    Guid ShopId,
    Guid? ActiveShopId,
    DateOnly EffectiveFrom,
    GstFilingFrequency FilingFrequency,
    AggregateTurnoverBand TurnoverBand,
    DateOnly? RegistrationDate,
    int ExpectedRevision,
    string Reason)
{
    public SessionClaims? Session { get; init; }
}

internal static class GstFilingProfileMapper
{
    public static GstFilingProfileDto ToDto(
        Shop shop,
        GstFilingProfileHistory history,
        DateOnly today,
        IReadOnlyDictionary<Guid, string> displayNames)
    {
        var inForce = history.InForceOn(today);
        var inForceDto = inForce is null ? null : MapRevision(inForce, displayNames);
        var revisions = history.Revisions
            .OrderByDescending(revision => revision.Revision)
            .Select(revision => MapRevision(revision, displayNames))
            .ToArray();

        return new GstFilingProfileDto(
            shop.Id,
            shop.GstRegistrationDate,
            history.LatestRevision,
            inForceDto,
            revisions);
    }

    private static GstFilingProfileRevisionDto MapRevision(
        ShopGstFilingProfileRevision revision,
        IReadOnlyDictionary<Guid, string> displayNames)
    {
        var declaredBy = displayNames.TryGetValue(revision.DeclaredByUserId, out var name)
            ? name
            : string.Empty;

        return new GstFilingProfileRevisionDto(
            revision.Revision,
            revision.EffectiveFrom,
            revision.FilingFrequency,
            revision.TurnoverBand,
            declaredBy,
            revision.DeclaredAt,
            revision.Reason);
    }
}
