using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ErrorOr;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Application.Features.Shops.Setup;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.Shops.GstCataloguePreparation;

public sealed record StartGstCatalogueScanCommand(
    Guid UserId,
    Guid ShopId,
    StartGstCatalogueScanRequest Request)
{
    public SessionClaims? Session { get; init; }
}

public sealed record GetLatestGstCatalogueScanQuery(Guid UserId, Guid ShopId)
{
    public SessionClaims? Session { get; init; }
}

public sealed record GetGstCatalogueScanQuery(
    Guid UserId,
    Guid ShopId,
    Guid ScanId,
    GstCatalogueScanRowStatus? Status = null,
    string? Search = null,
    int Page = 1,
    int PageSize = 25)
{
    public SessionClaims? Session { get; init; }
}

public sealed record RetryGstCatalogueScanCommand(
    Guid UserId,
    Guid ShopId,
    Guid ScanId,
    bool IncludeNeedsReview = false)
{
    public SessionClaims? Session { get; init; }
}

public static class GstCataloguePreparationMappers
{
#pragma warning disable CA1062 // An early guard on scan and shop would change handler failure order.
    public static bool MatchesActiveProfile(GstCatalogueScan scan, Shop shop)
    {
        if (shop.TaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
        {
            return false;
        }

        if (scan.TargetMode == GstCatalogueScanTargetMode.Committed
            && scan.TargetTaxProfileRevision.HasValue
            && scan.TargetTaxProfileRevision.Value != shop.TaxProfileRevision)
        {
            return false;
        }

        return scan.TargetTaxRegime == shop.TaxRegime
            && string.Equals(scan.TargetGstin, shop.GstNumber, StringComparison.Ordinal)
            && string.Equals(scan.TargetStateCode, shop.StateCode, StringComparison.Ordinal);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An early guard on scan would change handler failure order.
    public static GstCatalogueScanSummaryDto ToSummary(GstCatalogueScan scan, Shop shop) =>
        new(
            scan.Id,
            scan.Status,
            scan.TargetMode,
            scan.TargetTaxProfileRevision,
            scan.TargetTaxRegime,
            scan.TargetGstin,
            scan.TargetStateCode,
            scan.TargetEffectiveDate,
            scan.TargetMinHsnDigits,
            MatchesActiveProfile(scan, shop),
            scan.TotalCount,
            scan.ScannedCount,
            scan.ReadyCount,
            scan.NeedsReviewCount,
            scan.AppliedCount,
            scan.FailedCount,
            scan.LastErrorCode,
            scan.CreatedAt,
            scan.CompletedAt);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An early guard on row would change handler failure order.
    public static GstCatalogueScanRowDto ToRowDto(GstCatalogueScanRow row) =>
        new(
            row.Id,
            row.SellableKind,
            row.SellableId,
            row.DisplayName,
            row.VariantKey,
            row.Barcode,
            row.Uom,
            row.InputVersion,
            row.CurrentSellingPrice,
            row.CurrentHsnCode,
            row.CurrentSupplyClass,
            row.CurrentTaxRatePercent,
            row.CurrentTaxIncluded,
            row.Status,
            row.ProposedHsnCode,
            row.ProposedSupplyClass,
            row.ProposedTaxRatePercent,
            row.EvidenceSource,
            row.EvidenceSummary,
            row.ReviewReasonCode,
            row.GroupKey,
            row.EvaluatedAt,
            row.RowVersion);
#pragma warning restore CA1062

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public static string BuildFingerprint(
        GstCatalogueScanTargetMode mode,
        int? revision,
        TaxRegime regime,
        string? gstin,
        string stateCode,
        DateOnly effectiveDate,
        int minHsnDigits)
#pragma warning restore IB1004
    {
        var raw =
            $"{mode}|{revision?.ToString(
                CultureInfo.InvariantCulture) ?? "draft"}|{regime}|{gstin ?? ""}|{stateCode}|{effectiveDate:yyyy-MM-dd}|{minHsnDigits}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }
}

public sealed class StartGstCatalogueScanCommandHandler(
    ShopSetupAccess access,
    IGstCataloguePreparationRepository repository,
    IGstFilingProfileReader filingProfileReader,
    IBusinessClock businessClock,
    IGstCatalogueScanSignal wakeupSignal)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<GstCatalogueScanSummaryDto>> HandleAsync(
        StartGstCatalogueScanCommand command,
        CancellationToken ct)
    {
        var now = businessClock.UtcNow;
        var shouldSignal = false;
        var result = await access.WriteAsync<GstCatalogueScanSummaryDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                var resolved = await ResolveTargetAsync(shop, command.Request, now, token);
                if (resolved.IsError)
                {
                    return resolved.Errors;
                }

                var target = resolved.Value;
                var existing = await repository.FindActiveScanByFingerprintAsync(shop.Id, target.Fingerprint, token);
                if (existing is not null)
                {
                    return GstCataloguePreparationMappers.ToSummary(existing, shop);
                }

                var scan = GstCatalogueScan.Create(
                    shop.Id,
                    command.UserId,
                    target.Mode,
                    target.Revision,
                    target.Regime,
                    target.Gstin,
                    target.StateCode,
                    target.EffectiveDate,
                    target.MinHsnDigits,
                    target.Fingerprint);
                await repository.AddScanAsync(scan, token);
                shouldSignal = true;
                return GstCataloguePreparationMappers.ToSummary(scan, shop);
            },
            ct);

        if (!result.IsError && shouldSignal)
        {
            wakeupSignal.Signal();
        }

        return result;
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<ResolvedTarget>> ResolveTargetAsync(
        Shop shop,
        StartGstCatalogueScanRequest request,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var today = businessClock.GetBusinessDay(now, shop.BusinessTimeZoneId).Date;
        var hasDraftInput = request.TargetTaxRegime.HasValue
            || !string.IsNullOrWhiteSpace(request.TargetGstin)
            || !string.IsNullOrWhiteSpace(request.TargetStateCode);

        if (!hasDraftInput && shop.TaxRegime is TaxRegime.Regular or TaxRegime.Composition)
        {
            var minDigits = await GstGapRules.ResolveMinimumHsnDigitsAsync(shop, filingProfileReader, businessClock, ct)
                ?? (shop.TaxRegime == TaxRegime.Regular ? 4 : 0);
            var effectiveDate = request.TargetEffectiveDate ?? today;
            var fingerprint = GstCataloguePreparationMappers.BuildFingerprint(
                GstCatalogueScanTargetMode.Committed,
                shop.TaxProfileRevision,
                shop.TaxRegime,
                shop.GstNumber,
                shop.StateCode ?? string.Empty,
                effectiveDate,
                minDigits);
            return new ResolvedTarget(
                GstCatalogueScanTargetMode.Committed,
                shop.TaxProfileRevision,
                shop.TaxRegime,
                shop.GstNumber,
                shop.StateCode ?? string.Empty,
                effectiveDate,
                minDigits,
                fingerprint);
        }

        if (request.TargetTaxRegime is not (TaxRegime.Regular or TaxRegime.Composition))
        {
            return Errors.GstCataloguePreparation.DraftTargetRequired;
        }

        var gstin = Gstin.Normalize(request.TargetGstin);
        var state = string.IsNullOrWhiteSpace(request.TargetStateCode) ? null : request.TargetStateCode.Trim();
        if (gstin is null || !Gstin.IsValid(gstin) || !GstStateCodes.IsKnown(state))
        {
            return Errors.GstCataloguePreparation.DraftTargetRequired;
        }

        if (!string.Equals(Gstin.StateCodeOf(gstin), state, StringComparison.Ordinal))
        {
            return Domain.Common.Errors.TaxProfile.GstinStateMismatch;
        }

        var draftDate = request.TargetEffectiveDate ?? today;
        var draftMinDigits = request.TargetTaxRegime.Value == TaxRegime.Regular ? 4 : 0;
        var draftFingerprint = GstCataloguePreparationMappers.BuildFingerprint(
            GstCatalogueScanTargetMode.Draft,
            null,
            request.TargetTaxRegime.Value,
            gstin,
            state!,
            draftDate,
            draftMinDigits);
        return new ResolvedTarget(
            GstCatalogueScanTargetMode.Draft,
            null,
            request.TargetTaxRegime.Value,
            gstin,
            state!,
            draftDate,
            draftMinDigits,
            draftFingerprint);
    }

    private sealed record ResolvedTarget(
        GstCatalogueScanTargetMode Mode,
        int? Revision,
        TaxRegime Regime,
        string? Gstin,
        string StateCode,
        DateOnly EffectiveDate,
        int MinHsnDigits,
        string Fingerprint);
}

public sealed class GetLatestGstCatalogueScanQueryHandler(
    ShopSetupAccess access,
    IShopRepository shops,
    IGstCataloguePreparationRepository repository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public Task<ErrorOr<GstCatalogueScanSummaryDto?>> HandleAsync(
        GetLatestGstCatalogueScanQuery query,
        CancellationToken ct) =>
        access.ReadAsync<GstCatalogueScanSummaryDto?, GstCatalogueScanSummaryDto?>(
            query.Session,
            query.UserId,
            query.ShopId,
            async (role, token) =>
            {
                if (role != ShopRole.Owner)
                {
                    return (ErrorOr<GstCatalogueScanSummaryDto?>)Errors.Shop.UserIsNotOwner;
                }

                var shop = await shops.GetByIdAsync(query.ShopId, token);
                if (shop is null)
                {
                    return Errors.Shop.ShopNotFound;
                }

                var latest = await repository.GetLatestScanAsync(shop.Id, token);
                return latest is null
                    ? (GstCatalogueScanSummaryDto?)null
                    : GstCataloguePreparationMappers.ToSummary(latest, shop);
            },
            (summary, _) => summary,
            ct);
#pragma warning restore CA1062
}

public sealed class GetGstCatalogueScanQueryHandler(
    ShopSetupAccess access,
    IShopRepository shops,
    IGstCataloguePreparationRepository repository)
{
#pragma warning disable CA1062 // An early guard on query would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public Task<ErrorOr<GstCatalogueScanDetailsDto>> HandleAsync(
        GetGstCatalogueScanQuery query,
        CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        return access.ReadAsync<GstCatalogueScanDetailsDto, GstCatalogueScanDetailsDto>(
            query.Session,
            query.UserId,
            query.ShopId,
            async (role, token) =>
            {
                if (role != ShopRole.Owner)
                {
                    return (ErrorOr<GstCatalogueScanDetailsDto>)Errors.Shop.UserIsNotOwner;
                }

                var shop = await shops.GetByIdAsync(query.ShopId, token);
                if (shop is null)
                {
                    return Errors.Shop.ShopNotFound;
                }

                var scan = await repository.GetScanByIdAsync(shop.Id, query.ScanId, token);
                if (scan is null)
                {
                    return Errors.GstCataloguePreparation.ScanNotFound;
                }

                var (rows, total) = await repository.GetRowsPageAsync(
                    shop.Id,
                    scan.Id,
                    query.Status,
                    query.Search,
                    page,
                    pageSize,
                    token);

                return new GstCatalogueScanDetailsDto(
                    GstCataloguePreparationMappers.ToSummary(scan, shop),
                    page,
                    pageSize,
                    total,
                    rows.Select(GstCataloguePreparationMappers.ToRowDto).ToList());
            },
            (details, _) => details,
            ct);
    }
#pragma warning restore CA1062
}

public sealed class RetryGstCatalogueScanCommandHandler(
    ShopSetupAccess access,
    IGstCataloguePreparationRepository repository,
    IGstCatalogueScanSignal wakeupSignal)
{
#pragma warning disable CA1062 // An early guard on command would change handler failure order.
    [LicenceAction(LicenceAction.BasicShopSetup)]
    public async Task<ErrorOr<GstCatalogueScanSummaryDto>> HandleAsync(
        RetryGstCatalogueScanCommand command,
        CancellationToken ct)
    {
        var requeued = false;
        var result = await access.WriteAsync<GstCatalogueScanSummaryDto>(
            command.Session,
            command.UserId,
            command.ShopId,
            LicenceAction.BasicShopSetup,
            async (shop, lease, token) =>
            {
                if (ShopSetupAccess.Denial(lease.CurrentDecision(), allowSetup: true) is { } denied)
                {
                    return denied;
                }

                var scan = await repository.GetScanByIdAsync(shop.Id, command.ScanId, token);
                if (scan is null)
                {
                    return Errors.GstCataloguePreparation.ScanNotFound;
                }

                var retryable = await repository.GetRetryableRowsAsync(
                    shop.Id,
                    scan.Id,
                    command.IncludeNeedsReview,
                    token);
                foreach (var row in retryable)
                {
                    row.ResetForRetry();
                }

                if (retryable.Count > 0 || scan.Status == GstCatalogueScanStatus.Failed)
                {
                    scan.RequeueForRetry();
                    requeued = true;
                }

                return GstCataloguePreparationMappers.ToSummary(scan, shop);
            },
            ct);

        if (!result.IsError && requeued)
        {
            wakeupSignal.Signal();
        }

        return result;
    }
#pragma warning restore CA1062
}
