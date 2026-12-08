using System.Data;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Sales.Queries.ExportSales;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class TallyBatchExportStreamingProducer(
    ApplicationDbContext db,
    ITallyProfileStore profiles,
    TallyExportTracking tracking,
    TallyExportSnapshotSource source,
    TallyExportCatalog catalog,
    TallyExportXml xml,
    ITenantFileStore fileStore,
    TimeProvider clock) : IExportStreamingProducer
{
    public ExportJobKind Kind => ExportJobKind.TallyBatch;

    public async Task<ErrorOr<ExportJobProducedArtifact>> ProduceAsync(
        ExportJobExecutionContext context,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var parsed = ParseParameters(context.ParametersJson);
        if (parsed.IsError)
        {
            return parsed.Errors;
        }

        // Fast-path crash-retry idempotency: deterministic batchId == jobId avoids duplicate batches.
        var existingBeforeLock = await tracking.ReadBatchAsync(context.ShopId, context.JobId, cancellationToken);
        if (existingBeforeLock is not null)
        {
            return await TallyStreamingHelpers.ReplayExistingBatchAsync(
                existingBeforeLock,
                fileStore,
                destination,
                cancellationToken);
        }

        return await ExecuteTrackedTransactionAsync(context, parsed.Value, destination, cancellationToken);
    }

    private async Task<ErrorOr<ExportJobProducedArtifact>> ExecuteTrackedTransactionAsync(
        ExportJobExecutionContext context,
        TallyBatchJobParameters parameters,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var batchId = context.JobId;
        var run = new TrackedRun(context, parameters, batchId, destination, destination.Position, now);
        string? writtenStorageKey = null;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        try
        {
            // Lock order matches TallyExports.ExportAsync: shop first, then Tally profile.
            if (await tracking.LockShopForExportAsync(context.ShopId, cancellationToken) == Guid.Empty)
            {
                return Errors.Shop.ShopNotFound;
            }

            var settings = await tracking.LockProfileAsync(context.ShopId, cancellationToken);
            if (settings is null || !TallyProfileRules.IsName(settings.CompanyName))
            {
                return Errors.TallyExport.ProfileMissing;
            }

            if (await tracking.ReadBatchAsync(context.ShopId, batchId, cancellationToken) is { } existingUnderLock)
            {
                await transaction.RollbackAsync(cancellationToken);
                return await TallyStreamingHelpers.ReplayExistingBatchAsync(existingUnderLock, fileStore, destination, cancellationToken);
            }

            var rendered = await StreamTrackedPayloadAsync(run, settings, transaction, cancellationToken);
            if (rendered.IsError)
            {
                return rendered.Errors;
            }

            writtenStorageKey = TenantFileKeys.TallyBatch(context.ShopId, batchId);
            var batch = await ArchiveAndBuildBatchAsync(run, rendered.Value, writtenStorageKey, cancellationToken);
            tracking.Add(batch, rendered.Value.Result.Items, rendered.Value.Ledgers.NewParties);
            settings.RecordExport();
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            writtenStorageKey = null;

            return CreateArtifact(batchId, rendered.Value.Result.Metadata);
        }
        catch (Exception exception)
        {
            TallyStreamingHelpers.DiscardPendingTallyChanges(db);
            await TallyStreamingHelpers.DeleteArchiveBestEffortAsync(fileStore, context.ShopId, writtenStorageKey);
            if (TallyStreamingHelpers.IsConcurrent(exception))
            {
                return Errors.TallyExport.ConcurrentExport;
            }

            throw;
        }
    }

    private async Task<TallyExportBatch> ArchiveAndBuildBatchAsync(
        TrackedRun run,
        StreamedTallyBatch output,
        string storageKey,
        CancellationToken cancellationToken)
    {
        var contentSha256 = await TallyStreamingHelpers.HashAndArchiveStreamAsync(
            fileStore,
            run.Context.ShopId,
            storageKey,
            run.Destination,
            run.StartPosition,
            cancellationToken);
        var metadata = output.Result.Metadata;
        return TallyStreamingHelpers.BuildBatch(new TallyBatchBuildInput(
            run.BatchId,
            run.Context.ShopId,
            run.Context.RequestedByUserId,
            TallyExportXml.CompanyKey(output.Ledgers),
            run.Parameters.Scope,
            run.Parameters.Mode,
            run.Parameters.From,
            run.Parameters.To,
            run.Now,
            contentSha256,
            metadata.FileName,
            metadata.ContentType,
            storageKey,
            metadata.MasterCount,
            metadata.VoucherCount,
            metadata.AlterCount,
            metadata.CancelCount));
    }

    private static ExportJobProducedArtifact CreateArtifact(Guid batchId, TallyStreamFileMetadata metadata) =>
        new(
            metadata.FileName,
            metadata.ContentType,
            TallyStreamingHelpers.SerializeMetadata(
                batchId,
                metadata.MasterCount,
                metadata.VoucherCount,
                metadata.AlterCount,
                metadata.CancelCount));

    private async Task<ErrorOr<StreamedTallyBatch>> StreamTrackedPayloadAsync(
        TrackedRun run,
        ShopTallySettings settings,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var shop = await db.Shops
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == run.Context.ShopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var ledgerContext = await PrepareLedgersAsync(shop.Id, settings, run.Parameters.Scope, cancellationToken);
        if (ledgerContext.IsError)
        {
            return ledgerContext.Errors;
        }

        var (profile, ledgers, masterBudget) = ledgerContext.Value;
        var render = new TallyRenderRequest(
            shop.Id,
            run.Parameters.From,
            run.Parameters.To,
            run.Parameters.Scope,
            run.Parameters.Mode,
            run.Now,
            run.BatchId);
        var prepared = await source.LoadAsync(
            render,
            shop,
            profile,
            ledgers,
            transaction,
            masterBudget,
            cancellationToken);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        var written = await xml.WriteToStreamAsync(render, prepared.Value, run.Destination, cancellationToken);
        return written.IsError ? written.Errors : new StreamedTallyBatch(ledgers, written.Value);
    }

    private async Task<ErrorOr<(TallyProfileDto Profile, TallyLedgerResolver Ledgers, int RemainingBudget)>> PrepareLedgersAsync(
        Guid shopId,
        ShopTallySettings settings,
        TallyExportScope scope,
        CancellationToken cancellationToken)
    {
        var mappings = await profiles.GetMappingsAsync(shopId, cancellationToken);
        var profile = TallyProfileProjection.Project(settings, mappings);
        var frozen = await tracking.ReadPartyNamesAsync(
            shopId,
            (int)ExportReadLimits.SourceRows - mappings.Count,
            cancellationToken);
        var masterBudget = (int)ExportReadLimits.SourceRows - mappings.Count - frozen.Count;
        if (masterBudget < 0)
        {
            return Errors.Export.ReadLimitExceeded(
                ExportReadLimits.SourceRows,
                mappings.Count + frozen.Count,
                "tally",
                "xml");
        }

        var ledgers = new TallyLedgerResolver(profile, frozen, scope);
        var parties = await catalog.SeedPartiesAsync(shopId, ledgers, masterBudget, cancellationToken);
        if (parties.IsError)
        {
            return parties.Errors;
        }

        return (profile, ledgers, masterBudget - parties.Value);
    }

    private static ErrorOr<TallyBatchJobParameters> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        var root = document.RootElement;
        if (!ExportJobParameterReader.TryGetRequiredDate(root, "from", out var from)
            || !ExportJobParameterReader.TryGetRequiredDate(root, "to", out var to))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (from == DateOnly.MinValue || to == DateOnly.MaxValue)
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        if (SalesExportRange.Validate(from, to) is { } rangeError)
        {
            return rangeError;
        }

        if (!ExportJobParameterReader.TryGetOptionalString(root, "scope", out var rawScope))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        var scopeText = rawScope ?? nameof(TallyExportScope.All);
        if (!TallyStreamingHelpers.TryParseNonOpeningScope(scopeText, out var scope))
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        if (!ExportJobParameterReader.TryGetRequiredString(root, "mode", out var modeText)
            || !TallyStreamingHelpers.TryParseMode(modeText, out var mode))
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        return new TallyBatchJobParameters(from, to, scope, mode);
    }

    private sealed record TallyBatchJobParameters(
        DateOnly From,
        DateOnly To,
        TallyExportScope Scope,
        TallyExportMode Mode);

    private sealed record StreamedTallyBatch(TallyLedgerResolver Ledgers, TallyStreamRenderResult Result);

    private sealed record TrackedRun(
        ExportJobExecutionContext Context,
        TallyBatchJobParameters Parameters,
        Guid BatchId,
        Stream Destination,
        long StartPosition,
        DateTimeOffset Now);
}
