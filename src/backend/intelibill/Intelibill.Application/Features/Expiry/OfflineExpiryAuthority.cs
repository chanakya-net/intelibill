using ErrorOr;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Application.Common.Errors;
namespace Intelibill.Application.Features.Expiry;

public interface IOfflineExpiryAuthority
{
    Task<ErrorOr<IReadOnlyList<SaleExpiryDecision>>> ValidateAsync(
        OfflineSalePostingRequest request,
        IReadOnlyList<ValidatedSaleLine> lines,
        CancellationToken ct);
    Task<ErrorOr<IReadOnlyList<SaleExpiryDecision>>> ValidateFrozenAsync(
        Guid shopId,
        OfflineSaleSyncCommand sale,
        DateTimeOffset now,
        CancellationToken ct);
    Task<bool> VerifiesPostedSaleAsync(OfflineSubmission submission, Sale sale, CancellationToken ct);
}

/// <summary>Historical authority only. Never replaces it with today's online guard or a manager reason.</summary>
public sealed class OfflineExpiryAuthority(
    IOfflineExpiryEvidenceRepository evidence,
    IExpiryPolicyRepository policies,
    IShopRepository shops,
    IBusinessClock clock) : IOfflineExpiryAuthority
{
    public static Error ReviewRequired => Errors.Expiry.ReviewRequired;
#pragma warning disable CA1062 // An explicit null guard on request would change exception behavior.
    public async Task<ErrorOr<IReadOnlyList<SaleExpiryDecision>>> ValidateAsync(
        OfflineSalePostingRequest request,
        IReadOnlyList<ValidatedSaleLine> lines,
        CancellationToken ct)
    {
        if (lines.Where(
            x => x.Batch is not null).Any(
                x => x.Batch!.ShopId != request.ShopId
                    || !request.Sale.Items.Any(i => !i.IsServiceLine && i.InventoryBatchId == x.Batch.Id)))
        {
            return ReviewRequired;
        }

        return await ValidateFrozenAsync(request.ShopId, request.Sale, request.Now, ct);
    }
#pragma warning restore CA1062
#pragma warning disable CA1062 // An explicit null guard on sale would change exception behavior.
    public async Task<ErrorOr<IReadOnlyList<SaleExpiryDecision>>> ValidateFrozenAsync(
        Guid shopId,
        OfflineSaleSyncCommand sale,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (sale.Items is null || sale.Items.Any(x => x is null))
        {
            return ReviewRequired;
        }

        if (sale.Items.Any(x => x.ExpiryEvidence is not null) && sale.Items.Any(x => !x.IsServiceLine && x.ExpiryEvidence is null))
        {
            return ReviewRequired;
        }

        var shop = await shops.GetByIdAsync(shopId, ct);
        if (shop is null || sale.SoldAt > now)
        {
            return ReviewRequired;
        }

        var date = clock.GetBusinessDate(sale.SoldAt, shop.BusinessTimeZoneId);
        var decisions = new List<SaleExpiryDecision>();
        foreach (var line in sale.Items)
        {
            if (line.IsServiceLine)
            {
                if (line.ExpiryEvidence is not null)
                {
                    return ReviewRequired;
                }
                continue;
            }

            var result = await ValidateGoodsLineAsync(shopId, line, sale.SoldAt, date, ct);
            if (result.IsError)
            {
                return result.Errors;
            }

            decisions.Add(result.Value);
        }
        return decisions;
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<SaleExpiryDecision>> ValidateGoodsLineAsync(
        Guid shopId,
        OfflineSaleSyncLineCommand line,
        DateTimeOffset soldAt,
        DateOnly date,
        CancellationToken ct)
    {
        var historical = await policies.GetEffectiveAsync(shopId, line.ExpiryEvidence is { } supplied
            ? (await evidence.GetAsync(shopId, supplied.EvidenceId, ct))?.ItemId ?? Guid.Empty
            : await ResolveLegacyItemAsync(shopId, line.InventoryBatchId, ct), soldAt, ct);
        if (!historical.HistoryKnown || historical.Policy is null)
        {
            return ReviewRequired;
        }

        if (line.ExpiryEvidence is not { } proof)
        {
            if (!historical.IsPreFeatureBaseline || historical.Policy != ExpiryPolicy.Default ||
                !await evidence.HasRetainedCatalogAsync(shopId, historical.CatalogVersion, ct))
            {
                return ReviewRequired;
            }
            // Pre-feature Ignore proves policy eligibility, not historical date or batch-xmin facts.
            return new SaleExpiryDecision(
                Guid.Empty,
                await ResolveLegacyItemAsync(shopId, line.InventoryBatchId, ct),
                line.InventoryBatchId,
                line.Quantity,
                null,
                null,
                historical.Policy,
                historical.CatalogVersion,
                0,
                date,
                null,
                false,
                null,
                null,
                null);
        }

        var retained = await evidence.GetAsync(shopId, proof.EvidenceId, ct);
        if (retained is null
            || retained.BatchId != line.InventoryBatchId
            || await evidence.GetBatchItemAsync(shopId, retained.BatchId, ct) != retained.ItemId
            || !MatchesFrozenEvidence(retained, proof, soldAt, date)
            || historical.Policy != retained.EffectivePolicy
            || !await evidence.HasRetainedCatalogAsync(shopId, retained.CatalogVersion, ct)
            || await evidence.HasRelevantChangeAsync(shopId, retained.ItemId, retained.BatchId, retained.CatalogVersion, soldAt, ct))
        {
            return ReviewRequired;
        }

        var decision = ExpiryPolicyEvaluator.Evaluate(retained.BatchFacts, retained.EffectivePolicy, retained.CatalogVersion, date);
        if (!decision.Allowed || decision.RequiresApproval || (decision.ReasonCode ?? "Allowed") != proof.DecisionCode)
        {
            return ReviewRequired;
        }

        return new SaleExpiryDecision(
            Guid.Empty,
            retained.ItemId,
            retained.BatchId,
            line.Quantity,
            retained.BatchFacts.ExpiryDate,
            retained.BatchFacts.ManufacturingDate,
            retained.EffectivePolicy,
            retained.CatalogVersion,
            retained.BatchFacts.BatchVersion,
            date,
            decision.ReasonCode,
            decision.Warning,
            null,
            null,
            null);
    }

    private static bool MatchesFrozenEvidence(
        OfflineExpiryEvidence retained,
        OfflineExpiryLineEvidence proof,
        DateTimeOffset soldAt,
        DateOnly date) =>
        retained.BatchFacts.BatchId == retained.BatchId
        && retained.BatchFacts.ItemId == retained.ItemId
        && retained.CapturedAt <= soldAt
        && soldAt <= retained.ExpiresAt
        && retained.CatalogVersion == proof.CatalogVersion
        && retained.EffectivePolicy.Version == proof.PolicyVersion
        && retained.BatchFacts.ExpiryDate == proof.ExpiryDate
        && proof.BusinessDate == date;

    private async Task<Guid> ResolveLegacyItemAsync(Guid shopId, Guid batchId, CancellationToken ct)
    {
        // Legacy envelopes retain batch identity but predate per-lot evidence.
        return await evidence.GetBatchItemAsync(shopId, batchId, ct) ?? Guid.Empty;
    }
#pragma warning disable CA1062 // An explicit null guard on sale and submission would change exception behavior.
    public async Task<bool> VerifiesPostedSaleAsync(OfflineSubmission submission, Sale sale, CancellationToken ct)
    {
        if (sale.ShopId != submission.ShopId
            || sale.RequestHash != submission.PayloadHash
                || sale.DeviceId != submission.DeviceId || sale.ClientSaleId != submission.ClientSaleId)
        {
            return false;
        }

        var payload = OfflineSubmissionPayload.TryReadValidated(submission.ShopId, submission);
        if (payload is null || payload.Items.Where(x => !x.IsServiceLine).Any(x => x.ExpiryEvidence is null) ||
            payload.ClientSaleId?.Trim() != submission.ClientSaleId || payload.InvoiceNumber?.Trim() != submission.InvoiceNumber ||
            payload.SoldAt.UtcTicks / 10 != submission.ClaimedSoldAt.UtcTicks / 10
                || sale.SoldAt.UtcTicks / 10 != submission.ClaimedSoldAt.UtcTicks / 10 ||
            sale.InvoiceNumber != submission.InvoiceNumber)
        {
            return false;
        }
        // Identity and hash checks above bind the original instant to the posted sale. PostgreSQL
        // truncates timestamp columns to microseconds; the JSON payload retains all original ticks.
        var validated = await ValidateFrozenAsync(
            submission.ShopId,
            payload,
            submission.ReceivedAt > payload.SoldAt ? submission.ReceivedAt : payload.SoldAt,
            ct);
        return !validated.IsError && sale.ExpiryDecisions is not null && validated.Value.Count == sale.ExpiryDecisions.Count &&
            validated.Value.Zip(sale.ExpiryDecisions).All(pair => pair.First with { SaleId = sale.Id } == pair.Second);
    }
#pragma warning restore CA1062
}
