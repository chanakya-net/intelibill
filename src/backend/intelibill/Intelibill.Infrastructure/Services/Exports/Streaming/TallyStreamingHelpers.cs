using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class TallyStreamingHelpers
{
    // Archives are uploaded while the shop and Tally profile rows are locked, because the batch row that
    // references the archive must commit in the same transaction as the export it records. The budget bounds
    // how long slow or retrying blob storage can hold those locks; on expiry the export fails and rolls back.
    private static readonly TimeSpan ArchiveUploadBudget = TimeSpan.FromSeconds(60);

    public static CancellationTokenSource StartArchiveUploadBudget(CancellationToken cancellationToken)
    {
        var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(ArchiveUploadBudget);
        return budget;
    }

    private static readonly JsonSerializerOptions MetadataJsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string SerializeMetadata(
        Guid? batchId,
        int masterCount,
        int voucherCount,
        int alterCount,
        int cancelCount) =>
        JsonSerializer.Serialize(
            new TallyResultMetadata(
                batchId?.ToString("D"),
                masterCount,
                voucherCount,
                alterCount,
                cancelCount),
            MetadataJsonOptions);

    public static async Task<string> HashAndArchiveStreamAsync(
        ITenantFileStore fileStore,
        Guid shopId,
        string storageKey,
        Stream payloadStream,
        long startPosition,
        CancellationToken cancellationToken)
    {
        await payloadStream.FlushAsync(cancellationToken);
        payloadStream.Position = startPosition;

        var hashBytes = await SHA256.HashDataAsync(payloadStream, cancellationToken);
        var contentSha256 = Convert.ToHexString(hashBytes);
        payloadStream.Position = startPosition;

        using var budget = StartArchiveUploadBudget(cancellationToken);
        await using var archiveStream = await fileStore.OpenWriteAsync(
            shopId,
            storageKey,
            "application/gzip",
            budget.Token);
        await using var gzip = new GZipStream(archiveStream, CompressionLevel.Optimal, leaveOpen: true);
        await payloadStream.CopyToAsync(gzip, budget.Token);
        await gzip.FlushAsync(budget.Token);

        return contentSha256;
    }

    public static async Task<ErrorOr<ExportJobProducedArtifact>> ReplayExistingBatchAsync(
        TallyExportBatch existing,
        ITenantFileStore fileStore,
        Stream destination,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(existing.StorageKey))
        {
            await using var stored = await fileStore.OpenReadAsync(
                existing.ShopId,
                existing.StorageKey,
                cancellationToken);
            if (stored is null)
            {
                return Errors.TallyExport.BatchContentExpired;
            }

            await using var gzip = new GZipStream(stored.Content, CompressionMode.Decompress, leaveOpen: true);
            await gzip.CopyToAsync(destination, cancellationToken);
        }
        else if (existing.Content is not null)
        {
            using var memory = new MemoryStream(existing.Content, writable: false);
            await using var gzip = new GZipStream(memory, CompressionMode.Decompress, leaveOpen: true);
            await gzip.CopyToAsync(destination, cancellationToken);
        }
        else
        {
            return Errors.TallyExport.BatchContentExpired;
        }

        var metadataJson = SerializeMetadata(
            existing.Id,
            existing.MasterCount,
            existing.VoucherCount,
            existing.AlterCount,
            existing.CancelCount);
        return new ExportJobProducedArtifact(existing.FileName, existing.ContentType, metadataJson);
    }

    public static async Task DeleteArchiveBestEffortAsync(
        ITenantFileStore fileStore,
        Guid shopId,
        string? storageKey)
    {
        if (string.IsNullOrWhiteSpace(storageKey))
        {
            return;
        }

        try
        {
            await fileStore.DeleteAsync(shopId, storageKey, CancellationToken.None);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    public static void DiscardPendingTallyChanges(ApplicationDbContext db)
    {
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            if (entry.Entity is ExportJob)
            {
                continue;
            }

            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                entry.State = EntityState.Detached;
            }
        }
    }

    public static bool IsConcurrent(Exception exception) =>
        exception is DbUpdateConcurrencyException
        || (exception is DbUpdateException ? exception.InnerException : exception) is PostgresException
        {
            SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.LockNotAvailable,
        };

    public static TallyExportBatch BuildBatch(TallyBatchBuildInput input)
    {
        var batch = new TallyExportBatch
        {
            Id = input.BatchId,
            ShopId = input.ShopId,
            CompanyKey = input.CompanyKey,
            Scope = input.Scope.ToString(),
            Mode = input.Mode.ToString(),
            From = input.From,
            To = input.To,
            RequestedBy = input.Actor,
            RequestedAt = input.Now,
            MasterCount = input.MasterCount,
            VoucherCount = input.VoucherCount,
            AlterCount = input.AlterCount,
            CancelCount = input.CancelCount,
            ContentSha256 = input.ContentSha256,
            FileName = input.FileName,
            ContentType = input.ContentType,
        };
        batch.StoreInFileStore(input.StorageKey);
        return batch;
    }

    public static bool TryParseNonOpeningScope(string value, out TallyExportScope scope) =>
        Enum.TryParse(value, ignoreCase: true, out scope)
        && string.Equals(scope.ToString(), value, StringComparison.OrdinalIgnoreCase)
        && scope != TallyExportScope.OpeningBalances;

    public static bool TryParseMode(string value, out TallyExportMode mode) =>
        Enum.TryParse(value, ignoreCase: true, out mode)
        && string.Equals(mode.ToString(), value, StringComparison.OrdinalIgnoreCase);

    private sealed record TallyResultMetadata(
        string? TallyBatchId,
        int MasterCount,
        int VoucherCount,
        int AlterCount,
        int CancelCount);
}

internal sealed record TallyBatchBuildInput(
    Guid BatchId,
    Guid ShopId,
    Guid Actor,
    string CompanyKey,
    TallyExportScope Scope,
    TallyExportMode Mode,
    DateOnly From,
    DateOnly To,
    DateTimeOffset Now,
    string ContentSha256,
    string FileName,
    string ContentType,
    string StorageKey,
    int MasterCount,
    int VoucherCount,
    int AlterCount,
    int CancelCount);
