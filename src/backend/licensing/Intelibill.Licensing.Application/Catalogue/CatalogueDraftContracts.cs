using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>A full replacement of one plan draft. A null fact is saved as missing.</summary>
public sealed record PlanDraftRequest(
    int? ExpectedVersion,
    string? Kind,
    string? Name,
    long? MonthlyPricePaise,
    long? AnnualPricePaise,
    int? IncludedShops,
    int? MembersPerShop,
    bool? ExtraShopsOffered,
    long? ExtraShopMonthlyPricePaise,
    long? ExtraShopAnnualPricePaise,
    string? CustomerTermsVersion,
    string? RefundPolicyVersion,
    string? Reason,
    Guid? SourceVersionId = null,
    int? SourceExpectedVersion = null,
    Guid? ExpectedDraftVersionId = null);

public sealed record TrialPolicyDraftRequest(
    int? ExpectedVersion,
    int? ActiveMemberCap,
    int? MaxConcurrentTrialShops,
    string? TrialTermsVersion,
    Guid? SourceVersionId = null,
    int? SourceExpectedVersion = null,
    Guid? ExpectedDraftVersionId = null);

public sealed record PlanDraftView(
    Guid VersionId,
    int VersionNumber,
    string Status,
    int Version,
    string Name,
    string Currency,
    long? MonthlyPricePaise,
    long? AnnualPricePaise,
    int? IncludedShops,
    int? MembersPerShop,
    bool? ExtraShopsOffered,
    long? ExtraShopMonthlyPricePaise,
    long? ExtraShopAnnualPricePaise,
    string? CustomerTermsVersion,
    string? RefundPolicyVersion,
    string? NegotiationReason,
    string[] Missing,
    bool Complete,
    DateTimeOffset UpdatedAt);

public sealed record PlanItem(Guid PlanId, string Kind, PlanDraftView Draft);
public sealed record PlanPage(IReadOnlyList<PlanItem> Items, Guid? NextCursor);
public sealed record PlanDraftSaved(PlanItem Item, bool Created);

public sealed record TrialDraftView(
    Guid VersionId,
    int VersionNumber,
    string Status,
    int Version,
    int DurationDays,
    int? ActiveMemberCap,
    int? MaxConcurrentTrialShops,
    string? TrialTermsVersion,
    string[] Missing,
    bool Complete,
    DateTimeOffset UpdatedAt);

public sealed record TrialDraftEnvelope(TrialDraftView? Draft);
public sealed record TrialDraftSaved(TrialDraftEnvelope Body, bool Created);

public interface ICatalogueDraftStore
{
    /// <summary>One READ COMMITTED transaction, committed only when the operation succeeds.</summary>
    Task<ErrorOr<T>> InTransactionAsync<T>(Func<CancellationToken, Task<ErrorOr<T>>> operation, CancellationToken token);

    /// <summary>Lock order: the identity (shared), then its session; finally binds the catalogue context.</summary>
    Task<(AdminIdentity? Actor, AdminSession? Session)> LockAuthorityAsync(AdminSessionCaller caller, CancellationToken token);

    Task EnterCatalogueAsync(Guid adminId, CancellationToken token);
    Task<IReadOnlyList<(Plan Plan, PlanVersion Draft)>> ListPlanDraftsAsync(Guid? after, int take, CancellationToken token);
    Task<(Plan? Plan, PlanVersion? Draft)> LockPlanAsync(Guid planId, CancellationToken token);
    Task<TrialPolicyVersion?> ReadTrialDraftAsync(CancellationToken token);
    Task<TrialPolicyVersion?> LockTrialDraftAsync(CancellationToken token);
    Task<PlanVersion?> ReadPlanSourceAsync(Guid planId, Guid sourceId, CancellationToken token);
    Task<TrialPolicyVersion?> ReadTrialSourceAsync(Guid sourceId, CancellationToken token);
    Task<int> NextPlanVersionNumberAsync(Guid planId, CancellationToken token);
    Task<int> NextTrialVersionNumberAsync(CancellationToken token);
    void Add(object entity);
}
