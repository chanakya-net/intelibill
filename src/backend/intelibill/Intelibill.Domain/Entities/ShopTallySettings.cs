using ErrorOr;
using Intelibill.Domain.Common;

namespace Intelibill.Domain.Entities;

public sealed class ShopTallySettings
{
    public const int MaxCompanyNameLength = 100;

    public Guid ShopId { get; private set; }
    public int Version { get; private set; }
    public string? CompanyName { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }

    private ShopTallySettings()
    {
    }

    public static ShopTallySettings Create(Guid shopId) =>
        new() { ShopId = shopId };

    public static bool ContainsControlCharacter(string value) =>
        value.Any(char.IsControl);

    public ErrorOr<bool> ChangeCompanyName(string? name, Guid actor, DateTimeOffset now)
    {
        if (name is not null && ContainsControlCharacter(name))
        {
            return Errors.TallySettings.CompanyNameInvalid;
        }

        var normalized = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (normalized is not null && normalized.Length > MaxCompanyNameLength)
        {
            return Errors.TallySettings.CompanyNameTooLong;
        }

        if (string.Equals(CompanyName, normalized, StringComparison.Ordinal))
        {
            return false;
        }

        Version = checked(Version + 1);
        CompanyName = normalized;
        UpdatedAt = now;
        UpdatedByUserId = actor;
        return true;
    }
}
