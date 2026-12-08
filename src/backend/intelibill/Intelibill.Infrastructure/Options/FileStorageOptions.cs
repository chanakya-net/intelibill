using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Options;

public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";
    public const string LocalFilesystemProvider = "LocalFilesystem";
    public const string AzureBlobProvider = "AzureBlob";

    [Required]
    public string Provider { get; set; } = LocalFilesystemProvider;

    public string? LocalRootPath { get; set; }

    public string? BlobServiceUri { get; set; }

    [Required]
    public string ContainerName { get; set; } = "tenant-files";

    public string? ManagedIdentityClientId { get; set; }

    public string? TempDirectory { get; set; }

    [Range(1, 720)]
    public int ExportRetentionHours { get; set; } = 168;

    public string ResolveLocalRootPath() =>
        string.IsNullOrWhiteSpace(LocalRootPath)
            ? Path.Combine(Path.GetTempPath(), "intelibill-files")
            : LocalRootPath;

    public string ResolveTempDirectory() =>
        string.IsNullOrWhiteSpace(TempDirectory)
            ? Path.Combine(Path.GetTempPath(), "intelibill-export-staging")
            : TempDirectory;

    public string? ResolveManagedIdentityClientId() =>
        string.IsNullOrWhiteSpace(ManagedIdentityClientId)
            ? Environment.GetEnvironmentVariable("AZURE_CLIENT_ID")
            : ManagedIdentityClientId.Trim();
}

internal sealed class FileStorageOptionsValidator : IValidateOptions<FileStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, FileStorageOptions options)
    {
        var failures = new List<string>();
        var isLocal = string.Equals(
            options.Provider,
            FileStorageOptions.LocalFilesystemProvider,
            StringComparison.Ordinal);
        var isAzure = string.Equals(
            options.Provider,
            FileStorageOptions.AzureBlobProvider,
            StringComparison.Ordinal);

        if (!isLocal && !isAzure)
        {
            failures.Add(
                $"FileStorage:Provider must be '{FileStorageOptions.LocalFilesystemProvider}' " +
                $"or '{FileStorageOptions.AzureBlobProvider}'.");
        }

        if (isAzure)
        {
            if (string.IsNullOrWhiteSpace(options.BlobServiceUri)
                || !Uri.TryCreate(options.BlobServiceUri, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add("FileStorage:BlobServiceUri must be a valid https:// URI when Provider is AzureBlob.");
            }
        }

        if (string.IsNullOrWhiteSpace(options.ContainerName))
        {
            failures.Add("FileStorage:ContainerName is required.");
        }

        if (options.ExportRetentionHours is < 1 or > 720)
        {
            failures.Add("FileStorage:ExportRetentionHours must be between 1 and 720.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
