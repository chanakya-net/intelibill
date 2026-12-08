using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Options;

public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";
    public const string LocalFilesystemProvider = "LocalFilesystem";
    public const string AzureBlobProvider = "AzureBlob";

    // Must not outlive the blob lifecycle rule that deletes tenant-files/exports/ after 8 days
    // (.tofu/envs/dev/tenant-files-storage.tf), or completed jobs would offer files that are gone.
    public const int MaxExportRetentionHours = 192;

    [Required]
    public string Provider { get; set; } = LocalFilesystemProvider;

    public string? LocalRootPath { get; set; }

    public string? BlobServiceUri { get; set; }

    /// <summary>
    /// Local Azurite emulator connection string. Strictly refused outside Development and Testing.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Creates the blob container automatically on first use. Strictly refused outside Development and Testing.
    /// </summary>
    public bool CreateContainerIfNotExists { get; set; }

    [Required]
    public string ContainerName { get; set; } = "tenant-files";

    public string? ManagedIdentityClientId { get; set; }

    public string? TempDirectory { get; set; }

    [Range(1, MaxExportRetentionHours)]
    public int ExportRetentionHours { get; set; } = 168;

    public string ResolveLocalRootPath() =>
        string.IsNullOrWhiteSpace(LocalRootPath)
            ? Path.Combine(Path.GetTempPath(), "intelibill-files")
            : LocalRootPath;

    public string ResolveTempDirectory() =>
        string.IsNullOrWhiteSpace(TempDirectory)
            ? Path.Combine(Path.GetTempPath(), "intelibill-export-staging")
            : TempDirectory;
}

internal sealed class FileStorageOptionsValidator(IHostEnvironment? environment = null)
    : IValidateOptions<FileStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, FileStorageOptions options)
    {
        var failures = new List<string>();
        var allowLocalDevOptions = environment is not null
            && (environment.IsDevelopment() || environment.IsEnvironment("Testing"));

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

        ValidateLocalOnlyGuardrails(options, allowLocalDevOptions, failures);
        ValidateAzureTarget(options, isAzure, allowLocalDevOptions, failures);
        ValidateCommonBounds(options, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateLocalOnlyGuardrails(
        FileStorageOptions options,
        bool allowLocalDevOptions,
        List<string> failures)
    {
        if (!string.IsNullOrWhiteSpace(options.ConnectionString) && !allowLocalDevOptions)
        {
            failures.Add("FileStorage:ConnectionString is only permitted in Development or Testing environments.");
        }

        if (options.CreateContainerIfNotExists && !allowLocalDevOptions)
        {
            failures.Add(
                "FileStorage:CreateContainerIfNotExists is only permitted in Development or Testing environments.");
        }
    }

    private static void ValidateAzureTarget(
        FileStorageOptions options,
        bool isAzure,
        bool allowLocalDevOptions,
        List<string> failures)
    {
        if (!isAzure)
        {
            return;
        }

        var usesAllowedConnectionString =
            allowLocalDevOptions && !string.IsNullOrWhiteSpace(options.ConnectionString);
        if (usesAllowedConnectionString)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(options.BlobServiceUri)
            || !Uri.TryCreate(options.BlobServiceUri, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add("FileStorage:BlobServiceUri must be a valid https:// URI when Provider is AzureBlob.");
        }
    }

    private static void ValidateCommonBounds(FileStorageOptions options, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(options.ContainerName))
        {
            failures.Add("FileStorage:ContainerName is required.");
        }

        if (options.ExportRetentionHours is < 1 or > FileStorageOptions.MaxExportRetentionHours)
        {
            failures.Add($"FileStorage:ExportRetentionHours must be between 1 and {FileStorageOptions.MaxExportRetentionHours}.");
        }
    }
}
