using ErrorOr;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Exports.Jobs;

public sealed record ExportJobExecutionContext(
    Guid JobId,
    Guid ShopId,
    Guid RequestedByUserId,
    ExportJobKind Kind,
    string ParametersJson,
    DateTimeOffset RequestedAt);

public sealed record ExportJobProducedArtifact(
    string FileName,
    string ContentType,
    string? ResultMetadataJson = null);

public interface IExportStreamingProducer
{
    ExportJobKind Kind { get; }

    Task<ErrorOr<ExportJobProducedArtifact>> ProduceAsync(
        ExportJobExecutionContext context,
        Stream destination,
        CancellationToken cancellationToken);
}

public interface IExportJobRunner
{
    Task RunClaimedJobAsync(Guid shopId, Guid jobId, CancellationToken cancellationToken);
}

public interface IExportJobWakeupSignal
{
    ValueTask NotifyQueuedAsync(Guid shopId, Guid jobId, CancellationToken cancellationToken = default);
}

public interface IExportJobLimitPolicy
{
    int MaxActiveJobsPerShop { get; }
}
