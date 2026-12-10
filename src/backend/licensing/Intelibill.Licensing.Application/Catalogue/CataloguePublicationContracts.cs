using System.Text.Json;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Catalogue;

public sealed record PrepareCataloguePublication(Guid OperationKey, int ExpectedVersion, Guid? TrialPolicyVersionId, string? Reason);
public sealed record ConfirmCataloguePublication(
    Guid OperationKey,
    int ExpectedVersion,
    string? SnapshotHash,
    bool Confirmed,
    string? Otp = null);
public sealed record CataloguePublicationView(Guid OperationKey, Guid? PlanId, Guid VersionId, int ExpectedVersion,
    string SnapshotHash, JsonElement Snapshot, string Reason, DateTimeOffset? PublishedAt);

public interface ICataloguePublicationApproval
{
    CatalogueSource DraftSource { get; }
    string? Revision { get; }
    bool? PublicFixtureFilter { get; }
    bool HistoricalFixtureFilter { get; }
    string? AccountingTreatmentReference { get; }
    bool Allows(CatalogueSource source);
    bool Approves(string snapshotHash, Guid versionId, string trialTerms, string? customerTerms = null,
        string? refundPolicy = null);
}

public interface ICataloguePublicationStore
{
    Task MarkPublicCatalogueChangedAsync(bool developmentFixture, CancellationToken ct);
    Task LockOperationAsync(Guid adminId, Guid key, CancellationToken token);
    Task<CatalogueRetirement?> ReadRetirementAsync(Guid adminId, Guid key, CancellationToken token);
    Task<CataloguePreparation?> ReadPreparationAsync(Guid adminId, Guid key, CancellationToken token);
    Task<CataloguePublication?> ReadPublicationAsync(Guid versionId, CancellationToken token);
    Task<TrialPolicyVersion?> LockPublishedTrialAsync(CancellationToken token);
    Task<PlanVersion?> LockPublishedPlanAsync(Guid planId, CancellationToken token);
    Task FlushAsync(CancellationToken token);
}
