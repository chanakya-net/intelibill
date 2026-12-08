using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Options;

public sealed class AuditOptions
{
    public const string SectionName = "Audit";
    public const string AzureProvider = "Azure";
    public const string DisabledProvider = "Disabled";

    public const int MinShipIntervalMinutes = 1;
    public const int MaxShipIntervalMinutes = 60;
    public const int MinBatchEvents = 50;
    public const int MaxBatchEventsLimit = 2000;
    public const int MinBatchesPerShop = 1;
    public const int MaxBatchesPerShopLimit = 100;
    public const int MaxSearchWindowDays = 7;
    public const int MinLagAlertMultiplier = 1;
    public const int MaxLagAlertMultiplier = 10;

    [Required]
    public string Provider { get; set; } = AzureProvider;

    /// <summary>
    /// Creates the Blob container and recent daily Tables automatically for local Azurite.
    /// Strictly refused outside Development and Testing.
    /// </summary>
    public bool CreateIfNotExists { get; set; }

    [Range(MinShipIntervalMinutes, MaxShipIntervalMinutes)]
    public int ShipIntervalMinutes { get; set; } = 15;

    [Range(MinBatchEvents, MaxBatchEventsLimit)]
    public int MaxBatchEvents { get; set; } = 500;

    [Range(MinBatchesPerShop, MaxBatchesPerShopLimit)]
    public int MaxBatchesPerShopPerRun { get; set; } = 10;

    public string? BlobServiceUri { get; set; }

    public string? TableServiceUri { get; set; }

    /// <summary>
    /// Local Azurite emulator connection string. Strictly refused outside Development and Testing.
    /// </summary>
    public string? ConnectionString { get; set; }

    [Required]
    public string ContainerName { get; set; } = "audit";

    [Required]
    public string TableNamePrefix { get; set; } = "audit";

    public string? ManagedIdentityClientId { get; set; }

    [Range(1, MaxSearchWindowDays)]
    public int SearchWindowDays { get; set; } = 7;

    [Range(MinLagAlertMultiplier, MaxLagAlertMultiplier)]
    public int LagAlertMultiplier { get; set; } = 2;
}

internal sealed partial class AuditOptionsValidator(IHostEnvironment? environment = null)
    : IValidateOptions<AuditOptions>
{
    public ValidateOptionsResult Validate(string? name, AuditOptions options)
    {
        var failures = new List<string>();
        var allowLocalDevOptions = environment is not null
            && (environment.IsDevelopment() || environment.IsEnvironment("Testing"));

        var isAzure = string.Equals(options.Provider, AuditOptions.AzureProvider, StringComparison.Ordinal);
        var isDisabled = string.Equals(options.Provider, AuditOptions.DisabledProvider, StringComparison.Ordinal);

        if (!isAzure && !isDisabled)
        {
            failures.Add(
                $"Audit:Provider must be '{AuditOptions.AzureProvider}' or '{AuditOptions.DisabledProvider}'.");
        }

        ValidateLocalOnlyGuardrails(options, isDisabled, allowLocalDevOptions, failures);
        ValidateAzureTargets(options, isAzure, allowLocalDevOptions, failures);
        ValidateCommonBounds(options, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateLocalOnlyGuardrails(
        AuditOptions options,
        bool isDisabled,
        bool allowLocalDevOptions,
        List<string> failures)
    {
        if (isDisabled && !allowLocalDevOptions)
        {
            failures.Add("Audit:Provider = Disabled is only permitted in Development or Testing environments.");
        }

        if (!string.IsNullOrWhiteSpace(options.ConnectionString) && !allowLocalDevOptions)
        {
            failures.Add("Audit:ConnectionString is only permitted in Development or Testing environments.");
        }

        if (options.CreateIfNotExists && !allowLocalDevOptions)
        {
            failures.Add("Audit:CreateIfNotExists is only permitted in Development or Testing environments.");
        }
    }

    private static void ValidateAzureTargets(
        AuditOptions options,
        bool isAzure,
        bool allowLocalDevOptions,
        List<string> failures)
    {
        if (!isAzure)
        {
            return;
        }

        if (allowLocalDevOptions && !string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return;
        }

        if (!IsHttpsUri(options.BlobServiceUri))
        {
            failures.Add("Audit:BlobServiceUri must be a valid https:// URI when Provider is Azure.");
        }

        if (!IsHttpsUri(options.TableServiceUri))
        {
            failures.Add("Audit:TableServiceUri must be a valid https:// URI when Provider is Azure.");
        }
    }

    private static void ValidateCommonBounds(AuditOptions options, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(options.ContainerName))
        {
            failures.Add("Audit:ContainerName is required.");
        }

        if (string.IsNullOrWhiteSpace(options.TableNamePrefix)
            || options.TableNamePrefix.Length > 54
            || !TablePrefixPattern().IsMatch(options.TableNamePrefix))
        {
            failures.Add("Audit:TableNamePrefix must start with a letter and contain only ASCII letters and digits.");
        }

        if (options.ShipIntervalMinutes is < AuditOptions.MinShipIntervalMinutes or > AuditOptions.MaxShipIntervalMinutes)
        {
            failures.Add(
                $"Audit:ShipIntervalMinutes must be between {AuditOptions.MinShipIntervalMinutes} " +
                $"and {AuditOptions.MaxShipIntervalMinutes}.");
        }

        if (options.MaxBatchEvents is < AuditOptions.MinBatchEvents or > AuditOptions.MaxBatchEventsLimit)
        {
            failures.Add(
                $"Audit:MaxBatchEvents must be between {AuditOptions.MinBatchEvents} " +
                $"and {AuditOptions.MaxBatchEventsLimit}.");
        }

        if (options.MaxBatchesPerShopPerRun is < AuditOptions.MinBatchesPerShop or > AuditOptions.MaxBatchesPerShopLimit)
        {
            failures.Add(
                $"Audit:MaxBatchesPerShopPerRun must be between {AuditOptions.MinBatchesPerShop} " +
                $"and {AuditOptions.MaxBatchesPerShopLimit}.");
        }

        if (options.SearchWindowDays is < 1 or > AuditOptions.MaxSearchWindowDays)
        {
            failures.Add($"Audit:SearchWindowDays must be between 1 and {AuditOptions.MaxSearchWindowDays}.");
        }

        if (options.LagAlertMultiplier is < AuditOptions.MinLagAlertMultiplier or > AuditOptions.MaxLagAlertMultiplier)
        {
            failures.Add(
                $"Audit:LagAlertMultiplier must be between {AuditOptions.MinLagAlertMultiplier} and {AuditOptions.MaxLagAlertMultiplier}.");
        }
    }

    private static bool IsHttpsUri(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex TablePrefixPattern();
}
