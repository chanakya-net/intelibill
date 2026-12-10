namespace Intelibill.Licensing.Application.Registrations;

public sealed record RegisteredShopRequest(string? Query = null, string? After = null);
public sealed record RegisteredShop(Guid ShopId, string Name, string City, string ShopReference);
public sealed record RegisteredShopPage(IReadOnlyList<RegisteredShop> Items, string? NextCursor);
