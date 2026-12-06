using Intelibill.Application.Common.Security;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Features.Shops.TallySettings;

public sealed record ShopTallySettingsDto(Guid ShopId, string? CompanyName, int Version)
{
    internal static ShopTallySettingsDto From(Guid shopId, ShopTallySettings? settings) =>
        new(shopId, settings?.CompanyName, settings?.Version ?? 0);
}

public sealed record GetShopTallySettingsQuery(Guid ShopId, Guid ActorUserId, Guid? ActiveShopId);

public sealed record UpdateShopTallySettingsCommand(
    Guid ShopId,
    Guid ActorUserId,
    Guid? ActiveShopId,
    string? CompanyName,
    int ExpectedVersion)
{
    public SessionClaims? Session { get; init; }
}
