using System.Data;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using BusinessTimeZones = Intelibill.Domain.Common.BusinessTimeZones;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal sealed class TallyOpeningBalancesExportStreamingProducer(
    ApplicationDbContext db,
    ITallyProfileStore profiles,
    TallyExportTracking tracking,
    TallyExportCatalog catalog,
    ITallyOpeningBalancesExport openingBalances,
    ITenantFileStore fileStore,
    TimeProvider clock) : IExportStreamingProducer
{
    public ExportJobKind Kind => ExportJobKind.TallyOpeningBalances;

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
        DateOnly asOf,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var run = new OpeningRun(context, asOf, context.JobId, destination, destination.Position, now);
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

            if (await tracking.ReadBatchAsync(context.ShopId, run.BatchId, cancellationToken) is { } existingUnderLock)
            {
                await transaction.RollbackAsync(cancellationToken);
                return await TallyStreamingHelpers.ReplayExistingBatchAsync(existingUnderLock, fileStore, destination, cancellationToken);
            }

            var rendered = await StreamOpeningPayloadAsync(context.ShopId, asOf, settings, now, destination, cancellationToken);
            if (rendered.IsError)
            {
                return rendered.Errors;
            }

            writtenStorageKey = TenantFileKeys.TallyBatch(context.ShopId, run.BatchId);
            var batch = await ArchiveAndBuildBatchAsync(run, rendered.Value, writtenStorageKey, cancellationToken);
            tracking.Add(batch, [], rendered.Value.Ledgers.NewParties);
            settings.RecordExport();
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            writtenStorageKey = null;

            return CreateArtifact(run.BatchId, rendered.Value.Result);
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
        OpeningRun run,
        StreamedOpeningBalances output,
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
        return TallyStreamingHelpers.BuildBatch(new TallyBatchBuildInput(
            run.BatchId,
            run.Context.ShopId,
            run.Context.RequestedByUserId,
            TallyExportXml.CompanyKey(output.Ledgers),
            TallyExportScope.OpeningBalances,
            TallyExportMode.Full,
            run.AsOf,
            run.AsOf,
            run.Now,
            contentSha256,
            output.Result.FileName,
            output.Result.ContentType,
            storageKey,
            output.Result.MasterCount,
            VoucherCount: 0,
            AlterCount: 0,
            CancelCount: 0));
    }

    private static ExportJobProducedArtifact CreateArtifact(Guid batchId, TallyOpeningBalanceStreamResult result) =>
        new(
            result.FileName,
            result.ContentType,
            TallyStreamingHelpers.SerializeMetadata(
                batchId,
                result.MasterCount,
                voucherCount: 0,
                alterCount: 0,
                cancelCount: 0));

    private async Task<ErrorOr<StreamedOpeningBalances>> StreamOpeningPayloadAsync(
        Guid shopId,
        DateOnly asOf,
        ShopTallySettings settings,
        DateTimeOffset now,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var shop = await db.Shops
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == shopId, cancellationToken);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        var zone = BusinessTimeZones.Resolve(shop.BusinessTimeZoneId);
        if (asOf > DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime))
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        var mappings = await profiles.GetMappingsAsync(shop.Id, cancellationToken);
        var profile = TallyProfileProjection.Project(settings, mappings);
        var frozen = await tracking.ReadPartyNamesAsync(
            shop.Id,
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

        var ledgers = new TallyLedgerResolver(profile, frozen, TallyExportScope.OpeningBalances);
        var parties = await catalog.SeedPartiesAsync(shop.Id, ledgers, masterBudget, cancellationToken);
        if (parties.IsError)
        {
            return parties.Errors;
        }

        masterBudget -= parties.Value;
        var includesStock = profile.InvoiceMode == TallyProfileRules.ItemInvoice;
        var loaded = await openingBalances.LoadAsync(shop.Id, asOf, zone, includesStock, masterBudget, cancellationToken);
        if (loaded.IsError)
        {
            return loaded.Errors;
        }

        var written = TallyOpeningBalanceStreamWriter.WriteToStream(
            loaded.Value,
            ledgers,
            destination,
            cancellationToken);
        return written.IsError ? written.Errors : new StreamedOpeningBalances(ledgers, written.Value);
    }

    private static ErrorOr<DateOnly> ParseParameters(string parametersJson)
    {
        var parsedDoc = ExportJobParameterReader.ParseObject(parametersJson);
        if (parsedDoc.IsError)
        {
            return parsedDoc.Errors;
        }

        using var document = parsedDoc.Value;
        if (!ExportJobParameterReader.TryGetRequiredDate(document.RootElement, "asOf", out var asOf))
        {
            return Errors.ExportJob.InvalidParameters;
        }

        if (asOf == DateOnly.MinValue || asOf == DateOnly.MaxValue)
        {
            return Errors.TallyExport.SelectionInvalid;
        }

        return asOf;
    }

    private sealed record StreamedOpeningBalances(
        TallyLedgerResolver Ledgers,
        TallyOpeningBalanceStreamResult Result);

    private sealed record OpeningRun(
        ExportJobExecutionContext Context,
        DateOnly AsOf,
        Guid BatchId,
        Stream Destination,
        long StartPosition,
        DateTimeOffset Now);
}
