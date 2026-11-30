namespace Intelibill.Shared.Contracts.V1;

[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record ShopRegistrationV1(int Version, Guid EventId, Guid ShopId, long Revision,
    string Name, string City, string ShopReference)
{
    public const string Path = "/internal/licensing/v1/shop-registrations";
    public bool IsValid() => Version == 1 && EventId != Guid.Empty && ShopId != Guid.Empty && Revision > 0
        && ValidLabel(Name) && ValidLabel(City) && BusinessReferences.IsValid(ShopReference, "SHP");

    private static bool ValidLabel(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 120 && value == value.Trim();
}

public sealed record ShopRegistrationReceiptV1(Guid EventId, Guid ShopId, long Revision, string Digest);
