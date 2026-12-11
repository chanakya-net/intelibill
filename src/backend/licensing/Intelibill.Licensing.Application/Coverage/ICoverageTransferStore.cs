using ErrorOr;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Coverage;

/// <summary>
/// Persistence port for transfer proposals and billing-owner consents. Every method runs inside the caller's
/// delegation transaction, after live Billing Owner authorization and under both account locks for writes.
/// </summary>
public interface ICoverageTransferStore
{
    /// <summary>The other billing account of a proposal the caller's account is party to, for canonical pair locking.</summary>
    Task<Guid?> CounterpartyAsync(Guid account, Guid transfer, CancellationToken ct);
    Task<ErrorOr<CoverageTransferPreviewV1>> PreviewAsync(Guid source, Guid term, Guid actor,
        PreviewCoverageTransferV1 query, CancellationToken ct);
    Task<ErrorOr<CoverageTransferV1>> RequestAsync(Guid source, Guid term, Guid actor,
        RequestCoverageTransferV1 command, CancellationToken ct);
    Task<ErrorOr<CoverageTransferV1>> RecoverAsync(Guid source, Guid term, Guid actor, Guid key, CancellationToken ct);
    Task<ErrorOr<CoverageTransferListV1>> ListAsync(Guid account, Guid actor, CancellationToken ct);
    Task<ErrorOr<CoverageTransferV1>> ReadAsync(Guid account, Guid actor, Guid transfer, CancellationToken ct);
    Task<ErrorOr<CoverageTransferOwnerTermsV1>> OwnerReadAsync(Guid source, Guid shop, Guid transfer, CancellationToken ct);
    Task<ErrorOr<CoverageTransferV1>> DecideAsync(
        Guid account,
        Guid actor,
        Guid transfer,
        (string Purpose, string Kind) consent,
        CoverageTransferDecisionV1 decision,
        CancellationToken ct);
    Task<ErrorOr<CoverageTransferV1>> RecoverDecisionAsync(Guid account, Guid actor, Guid transfer, string purpose,
        Guid key, CancellationToken ct);
}
