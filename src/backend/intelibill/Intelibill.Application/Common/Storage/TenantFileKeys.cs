using System.Text.RegularExpressions;

namespace Intelibill.Application.Common.Storage;

/// <summary>
/// Category-first storage keys shared by local filesystem and Azure Blob storage.
/// The leading category lets Azure lifecycle rules expire exports and Tally batches
/// independently while retaining statutory imports.
/// </summary>
public static partial class TenantFileKeys
{
    public static string ExportJob(Guid shopId, Guid jobId)
    {
        EnsureNonEmpty(shopId, nameof(shopId));
        EnsureNonEmpty(jobId, nameof(jobId));
        return $"exports/{shopId:N}/{jobId:N}";
    }

    public static string TallyBatch(Guid shopId, Guid batchId)
    {
        EnsureNonEmpty(shopId, nameof(shopId));
        EnsureNonEmpty(batchId, nameof(batchId));
        return $"tally-batches/{shopId:N}/{batchId:N}";
    }

    public static string Gstr2bImport(Guid shopId, Guid importId)
    {
        EnsureNonEmpty(shopId, nameof(shopId));
        EnsureNonEmpty(importId, nameof(importId));
        return $"gstr2b-imports/{shopId:N}/{importId:N}";
    }

    public static void Validate(Guid shopId, string key)
    {
        EnsureNonEmpty(shopId, nameof(shopId));
        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentException("Storage key must not be empty.", nameof(key));
        }

        var match = KeyPattern().Match(key);
        if (!match.Success)
        {
            throw new ArgumentException("Storage key does not match the required tenant key format.", nameof(key));
        }

        var expectedShopSegment = shopId.ToString("N");
        var keyShopSegment = match.Groups["shop"].Value;
        if (!string.Equals(keyShopSegment, expectedShopSegment, StringComparison.Ordinal))
        {
            throw new ArgumentException("Storage key does not belong to the requested shop.", nameof(key));
        }
    }

    private static void EnsureNonEmpty(Guid id, string paramName)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Identifier must not be empty.", paramName);
        }
    }

    [GeneratedRegex(
        @"^(exports|tally-batches|gstr2b-imports)/(?<shop>[0-9a-f]{32})/[0-9a-f]{32}$",
        RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
